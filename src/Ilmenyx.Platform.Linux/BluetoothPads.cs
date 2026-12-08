// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.RegularExpressions;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Linux;

/// <summary>"Desligar" for a Bluetooth pad: asks BlueZ (as the user, no root) to drop the connection, through <c>bluetoothctl disconnect MAC</c> on the host. USB pads cannot be powered off from the PC.</summary>
public static partial class BluetoothPads
{
    [GeneratedRegex("^([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$")] private static partial Regex MacPattern();

    public static bool IsMac(string? s) => s is { Length: 17 } && MacPattern().IsMatch(s);

    /// <summary>The pad's Bluetooth address (its uniq, kept in <see cref="GamepadInfo.Id"/>) when it is a Bluetooth pad and the value is a well-formed MAC; otherwise null.</summary>
    public static string? MacOf(GamepadInfo g)
    {
        if (g.Bus != GamepadBus.Bluetooth) return null;
        var parts = g.Id.Split(':', 3);
        return parts.Length == 3 && IsMac(parts[2]) ? parts[2].ToUpperInvariant() : null;
    }

    public static IReadOnlyList<string> DisconnectArguments(string mac) => IsMac(mac) ? ["disconnect", mac.ToUpperInvariant()] : throw new ArgumentException("Not a Bluetooth address.", nameof(mac));

    /// <summary>bluetoothctl prints "Successful disconnected" (and "Failed to disconnect" otherwise) and often exits 0 either way, so the text decides.</summary>
    public static bool Succeeded(int exitCode, string output) => exitCode == 0 && output.Contains("Successful disconnected", StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> DisconnectAsync(GamepadInfo g, CancellationToken ct)
    {
        if (MacOf(g) is not { } mac) return false;
        try { var (code, output) = await BoundedProcess.RunAsync("bluetoothctl", DisconnectArguments(mac), TimeSpan.FromSeconds(10), 8192, ct); return Succeeded(code, output); }
        catch (Exception e) when (e is IOException or FileNotFoundException or System.ComponentModel.Win32Exception or TimeoutException or OperationCanceledException) { return false; }
    }
}
