// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using System.Text.Json;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>The few power calls of Windows that need no administrator; replaceable so tests never change the machine's power.</summary>
public interface IPowerSchemes
{
    IReadOnlyList<Guid> Schemes();
    Guid? Active();
    bool SetActive(Guid scheme);
    /// <summary>The "power mode" of Windows (overlay); null when this Windows does not offer it.</summary>
    Guid? Overlay();
    bool SetOverlay(Guid overlay);
}

/// <summary>
/// High performance only while a game runs: the High performance scheme when the machine has it, else (on Balanced) the "Best performance" power mode.
/// Never creates, changes or deletes a scheme. The previous value is kept on disk until it is put back, so a crash can be undone on the next start.
/// </summary>
public sealed class WindowsPowerPlan(IPowerSchemes power, string? restoreFile = null)
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    /// <summary>One per process: the count of running games has to be shared.</summary>
    public static WindowsPowerPlan Shared { get; } = new(new WindowsPowerSchemes());

    private sealed record Saved(bool Overlay, Guid Previous);
    private readonly object gate = new();
    private Saved? saved;
    private int games;

    private string RestoreFile => restoreFile ?? Path.Combine(IlmenyxPaths.ConfigFolder(), "power-restore.json");

    /// <summary>Raises the power for one game. Dispose when it closes (the last one puts the previous value back). Null when there is nothing to activate or Windows refused.</summary>
    public IDisposable? Raise()
    {
        lock (gate)
        {
            try
            {
                if (!Activate()) return null;
                games++;
                return new Game(this);
            }
            catch (Exception e) when (Expected(e)) { return null; }
        }
    }

    /// <summary>Puts back what a previous run of Ilmenyx left raised. Call at startup; does nothing while a game of this process holds the plan.</summary>
    public void RestoreLeftover()
    {
        lock (gate)
        {
            if (games > 0) return;
            try
            {
                if (!File.Exists(RestoreFile)) return;
                Saved? left = null;
                try { left = JsonSerializer.Deserialize<Saved>(File.ReadAllText(RestoreFile)); }
                catch (JsonException) { }
                Restore(left);
            }
            catch (Exception e) when (Expected(e)) { }
        }
    }

    private bool Activate()
    {
        if (power.Active() is not { } active) return false;
        if (active == HighPerformance) return true;
        if (power.Schemes().Contains(HighPerformance)) return Change(new(false, active), () => power.SetActive(HighPerformance));
        if (active != Balanced || power.Overlay() is not { } overlay) return false;
        return overlay == BestPerformance || Change(new(true, overlay), () => power.SetOverlay(BestPerformance));
    }

    // The file comes first: a crash between the two steps must not leave the machine raised with no way back.
    private bool Change(Saved previous, Func<bool> set)
    {
        Write(previous);
        if (set()) { saved = previous; return true; }
        if (saved is null) File.Delete(RestoreFile); else Write(saved);
        return false;
    }

    private void Write(Saved value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RestoreFile)!);
        string temp = RestoreFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value));
        File.Move(temp, RestoreFile, true);
    }

    // Only undoes our own value: a choice the user made in the meantime stays. A refused call keeps the file for the next start.
    private void Restore(Saved? previous)
    {
        if (previous is { Overlay: true })
        {
            if (power.Overlay() == BestPerformance && !power.SetOverlay(previous.Previous)) return;
        }
        else if (previous is not null && previous.Previous != Guid.Empty)
        {
            if (power.Active() == HighPerformance && !power.SetActive(previous.Previous)) return;
        }
        File.Delete(RestoreFile);
        saved = null;
    }

    private void Release()
    {
        lock (gate)
        {
            if (--games > 0 || saved is null) return;
            try { Restore(saved); }
            catch (Exception e) when (Expected(e)) { }
        }
    }

    private static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException;

    private sealed class Game(WindowsPowerPlan plan) : IDisposable
    {
        private WindowsPowerPlan? owner = plan;
        public void Dispose() => Interlocked.Exchange(ref owner, null)?.Release();
    }
}

internal sealed class WindowsPowerSchemes : IPowerSchemes
{
    public IReadOnlyList<Guid> Schemes()
    {
        var list = new List<Guid>();
        var buffer = new byte[16];
        for (uint i = 0; ; i++)
        {
            uint size = 16;
            if (PowerEnumerate(0, 0, 0, 16 /* ACCESS_SCHEME */, i, buffer, ref size) != 0) return list;
            list.Add(new Guid(buffer));
        }
    }

    public Guid? Active()
    {
        if (PowerGetActiveScheme(0, out nint p) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(p); }
        finally { LocalFree(p); }
    }

    public bool SetActive(Guid scheme) => PowerSetActiveScheme(0, in scheme) == 0;

    // The overlay functions are exported but undocumented: an older or newer Windows may not have them.
    public Guid? Overlay()
    {
        try { return PowerGetEffectiveOverlayScheme(out var overlay) == 0 ? overlay : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    public bool SetOverlay(Guid overlay)
    {
        try { return PowerSetActiveOverlayScheme(overlay) == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(nint root, nint scheme, nint subGroup, int flags, uint index, byte[] buffer, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid overlay);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
