// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>A game controller of the HID stack (usage page 1, joystick or gamepad).</summary>
public sealed record HidPad(string Path, int Vid, int Pid, string Name, string Serial, int InputLength, IReadOnlyList<HidField> Layout)
{
    /// <summary>The HID twin of a pad that XInput already gives (Windows puts "IG_" in its path).</summary>
    public bool IsXInput => Path.Contains("&ig_", StringComparison.OrdinalIgnoreCase);
    /// <summary>The path of a Bluetooth HID device starts with its service id: classic (1124) or low energy (1812).</summary>
    public bool Bluetooth => Path.Contains("{00001124-", StringComparison.OrdinalIgnoreCase) || Path.Contains("{00001812-", StringComparison.OrdinalIgnoreCase);
}

/// <summary>An open HID pad. A read returns 0 or throws IOException when the pad is gone, and ends at once when cancelled.</summary>
public interface IPadDevice : IDisposable
{
    bool CanWrite { get; }
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
    ValueTask<bool> WriteAsync(byte[] report, CancellationToken ct);
    /// <summary>Asks for a feature report; its content is not used (the request alone switches PlayStation pads to the full Bluetooth report).</summary>
    void RequestFeature(byte reportId);
}

/// <summary>Device access of <see cref="WindowsGamepads"/>: the real one is <see cref="WindowsPadSource"/>; tests and the simulator feed raw reports.</summary>
public interface IPadSource
{
    IReadOnlyList<HidPad> ListHid();
    /// <summary>Opens a pad for reading and, when Windows allows, writing. Throws IOException when it cannot be read.</summary>
    IPadDevice Open(string path);
    /// <summary>Copies the 16-byte XINPUT_STATE of a slot (0..3); false when nothing is connected there.</summary>
    bool XInputState(int slot, Span<byte> state);
    (int Vid, int Pid)? XInputIds(int slot);
    (int Type, int Level)? XInputBattery(int slot);
    bool XInputVibrate(int slot, ushort strong, ushort weak);
}

/// <summary>
/// Pads on Windows: Xbox ones through XInput, everything else through raw HID (works without the window in focus, never exclusive). Same shape as the Linux LinuxGamepads.
/// Each reader opens the device for itself, so the page, the navigation and the hotkey can read the same pad.
/// </summary>
public sealed class WindowsGamepads(IPadSource source)
{
    public const int MaxRumbleMs = 1000, PollMs = 5;
    private const string XInputPrefix = "xinput:";
    public static WindowsGamepads Default { get; } = new(new WindowsPadSource());

    private enum Kind { Generic, DualShock4, DualSense, SwitchPro }
    private readonly ConcurrentDictionary<string, HidPad> pads = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (GamepadBattery Battery, long At)> batteries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> writable = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (byte R, byte G, byte B)> colors = new(StringComparer.OrdinalIgnoreCase); // the pad cannot be asked for its colour: only what we set is known
    private int sequence;

    private static Kind KindOf(HidPad p) => (p.Vid, p.Pid) switch { (0x054c, 0x05c4 or 0x09cc or 0x0ba0) => Kind.DualShock4, (0x054c, 0x0ce6 or 0x0df2) => Kind.DualSense, (0x057e, 0x2009) => Kind.SwitchPro, _ => Kind.Generic };
    private static bool IsPlayStation(HidPad p) => KindOf(p) is Kind.DualShock4 or Kind.DualSense;
    private static int? Slot(string path) => path.StartsWith(XInputPrefix, StringComparison.Ordinal) ? path[^1] - '0' : null;
    private static long NowUs() => (long)Stopwatch.GetElapsedTime(0).TotalMicroseconds;

    // ---- discovery ----

    /// <summary><see cref="Enumerate"/> with the names the user gave (settings), so every screen lists the pad under the same name.</summary>
    public IReadOnlyList<GamepadInfo> EnumerateNamed()
    {
        var names = IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).ControllerNames;
        return Enumerate().Select(g => ControllerNames.Apply(g, names)).ToList();
    }

    public IReadOnlyList<GamepadInfo> Enumerate()
    {
        var hid = source.ListHid(); var list = new List<GamepadInfo>();
        foreach (var gone in pads.Keys.Except(hid.Select(h => h.Path), StringComparer.OrdinalIgnoreCase).ToList()) { pads.TryRemove(gone, out _); batteries.TryRemove(gone, out _); writable.TryRemove(gone, out _); colors.TryRemove(gone, out _); }
        var twins = hid.Where(h => h.IsXInput).ToList();
        Span<byte> state = stackalloc byte[16];
        for (int slot = 0; slot < 4; slot++)
        {
            if (!source.XInputState(slot, state)) continue;
            var (vid, pid) = source.XInputIds(slot) ?? (twins.Count == 1 ? (twins[0].Vid, twins[0].Pid) : (0x045e, 0x028e));
            var twin = twins.FirstOrDefault(t => t.Vid == vid && t.Pid == pid);
            // The slot is the only stable thing XInput gives. The family is Xbox for every brand: that is the layout XInput reports.
            list.Add(new($"{vid:x4}:{pid:x4}:xinput-{slot}", twin?.Name is { Length: > 0 } n ? n : L.T("Controle Xbox"), vid, pid, twin is null ? GamepadBus.Other : twin.Bluetooth ? GamepadBus.Bluetooth : GamepadBus.Usb, GamepadFamily.Xbox, XInputPrefix + slot));
        }
        foreach (var h in hid.Where(h => !h.IsXInput))
        {
            pads[h.Path] = h;
            string id = Id(h, h.Serial.Length > 0 ? h.Serial : h.Path);
            if (list.Any(g => g.Id == id)) id = Id(h, h.Path); // cheap pads share one made-up serial
            string? sensors = IsPlayStation(h) ? h.Path : null;
            list.Add(new(id, h.Name.Length > 0 ? h.Name : L.T("Controle"), h.Vid, h.Pid, h.Bluetooth ? GamepadBus.Bluetooth : GamepadBus.Usb, GamepadInfo.FamilyFor(h.Vid), h.Path) { TouchpadPath = sensors, MotionPath = sensors });
        }
        return list;
    }

    /// <summary>Hashed: the serial of a PlayStation pad is its Bluetooth address, which must not reach the interface or the settings file.</summary>
    private static string Id(HidPad h, string stable) => $"{h.Vid:x4}:{h.Pid:x4}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(stable.ToLowerInvariant())))[..12]}";

    // ---- reading ----

    /// <summary>Calls <paramref name="onState"/> for each report until cancelled or the pad goes away.</summary>
    public Task RunAsync(GamepadInfo g, Action<GamepadState> onState, CancellationToken ct) =>
        Slot(g.EventPath) is { } slot ? Task.Factory.StartNew(() => PollXInput(slot, onState, ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default) : ReportsAsync(g.EventPath, r => onState(r.State), ct);

    public Task RunTouchpadAsync(string path, Action<TouchpadState> onTouch, CancellationToken ct) => ReportsAsync(path, r => { if (r.Touch is { } t) onTouch(t); }, ct);
    public Task RunMotionAsync(string path, Action<MotionSample> onSample, CancellationToken ct) => ReportsAsync(path, r => { if (r.Motion is { } m) onSample(m); }, ct);

    /// <summary>XInput has no event: polls and publishes the first state and then only what changed (the packet number says it).</summary>
    private void PollXInput(int slot, Action<GamepadState> onState, CancellationToken ct)
    {
        var state = new byte[16]; uint? last = null;
        using var timer = new FastTimer();
        do
        {
            if (!source.XInputState(slot, state)) return;
            uint packet = BitConverter.ToUInt32(state);
            if (packet == last) continue;
            last = packet;
            if (PadParsers.XInput(state, NowUs()) is { } s) onState(s);
        }
        while (!ct.WaitHandle.WaitOne(PollMs));
    }

    private Task ReportsAsync(string path, Action<PadReport> on, CancellationToken ct) => Task.Run(async () =>
    {
        if (!pads.TryGetValue(path, out var pad)) return; // unplugged since it was listed
        using var device = Open(path);
        var kind = KindOf(pad);
        var buffer = new byte[Math.Max(pad.InputLength, 64)];
        try
        {
            await ActivateAsync(kind, pad.Bluetooth, device, ct);
            var read = device.ReadAsync(buffer, ct).AsTask();
            // A simple pad may report only on change: without a first state at rest, the first press would be taken for a button already held.
            if (kind == Kind.Generic && await Task.WhenAny(read, Task.Delay(150, ct)) != read && !ct.IsCancellationRequested) on(new(Rest(pad.Layout)));
            while (true)
            {
                int n = await read;
                if (n <= 0 || ct.IsCancellationRequested) return;
                if (Parse(pad, kind, buffer.AsSpan(0, n)) is { } r) { if (r.Battery is { } b) batteries[path] = (b, Environment.TickCount64); on(r); }
                read = device.ReadAsync(buffer, ct).AsTask();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { } // cancelled, or unplugged while reading
    }, CancellationToken.None);

    private static PadReport? Parse(HidPad pad, Kind kind, ReadOnlySpan<byte> d) => kind switch
    {
        Kind.DualShock4 => PadParsers.DualShock4(d, pad.Bluetooth, NowUs(), pad.Pid == 0x0ba0),
        Kind.DualSense => PadParsers.DualSense(d, pad.Bluetooth, NowUs()),
        Kind.SwitchPro => PadParsers.SwitchPro(d, NowUs()),
        _ => PadParsers.Generic(pad.Layout, d, NowUs()),
    };

    /// <summary>The pad at rest, with null only for what it does not have.</summary>
    private static GamepadState Rest(IReadOnlyList<HidField> layout)
    {
        int bytes = layout.Max(f => f.Bit + f.Bits + 7) / 8; var probe = new byte[bytes]; probe[0] = (byte)layout[0].ReportId;
        var has = PadParsers.Generic(layout, probe, NowUs())?.State ?? GamepadState.Empty;
        return new(has.LeftX is null ? null : 0, has.LeftY is null ? null : 0, has.RightX is null ? null : 0, has.RightY is null ? null : 0, has.LeftTrigger is null ? null : 0, has.RightTrigger is null ? null : 0,
            has.DPadX is null ? null : 0, has.DPadY is null ? null : 0, new HashSet<string>()) { TimeUs = has.TimeUs };
    }

    private IPadDevice Open(string path) { var d = source.Open(path); writable[path] = d.CanWrite; return d; }

    /// <summary>What a pad needs before it sends full reports: any calibration request for PlayStation on Bluetooth, the USB handshake for the Switch Pro (which then stays in USB mode).</summary>
    private static async Task ActivateAsync(Kind kind, bool bluetooth, IPadDevice d, CancellationToken ct)
    {
        if (bluetooth && kind == Kind.DualShock4) d.RequestFeature(0x02);
        else if (bluetooth && kind == Kind.DualSense) d.RequestFeature(0x05);
        else if (!bluetooth && kind == Kind.SwitchPro && d.CanWrite)
        {
            await d.WriteAsync([0x80, 0x02], ct);
            await Task.Delay(50, ct);
            await d.WriteAsync([0x80, 0x04], ct);
        }
    }

    // ---- battery, light, vibration ----

    /// <summary>From the last report of a running reader or, with none, from a short read of its own (up to 400 ms). Null when the pad does not say.</summary>
    public GamepadBattery? ReadBattery(GamepadInfo g)
    {
        if (Slot(g.EventPath) is { } slot) return source.XInputBattery(slot) is { } x ? PadParsers.XInputBattery(x.Type, x.Level) : null;
        if (!pads.TryGetValue(g.EventPath, out var pad) || KindOf(pad) == Kind.Generic) return null;
        if (batteries.TryGetValue(g.EventPath, out var known) && Environment.TickCount64 - known.At < 5000) return known.Battery;
        GamepadBattery? found = null;
        using var stop = new CancellationTokenSource(400);
        try { ReportsAsync(g.EventPath, r => { if (r.Battery is { } b) { found = b; stop.Cancel(); } }, stop.Token).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>The light bar of PlayStation pads; <see cref="GamepadLight.Known"/> is false until Ilmenyx sets a colour.</summary>
    public GamepadLight? ReadLight(GamepadInfo g)
    {
        if (!pads.TryGetValue(g.EventPath, out var pad) || !IsPlayStation(pad)) return null;
        if (!writable.TryGetValue(g.EventPath, out bool can)) using (var d = Open(g.EventPath)) can = d.CanWrite;
        return colors.TryGetValue(g.EventPath, out var c) ? new(c.R, c.G, c.B, can) : new(0, 0, 0, can) { Known = false };
    }

    public bool SetLight(GamepadInfo g, int r, int gr, int b)
    {
        if (!pads.TryGetValue(g.EventPath, out var pad) || !IsPlayStation(pad)) return false;
        var color = ((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(gr, 0, 255), (byte)Math.Clamp(b, 0, 255));
        byte[][] reports = KindOf(pad) == Kind.DualShock4 ? [PadOutput.DualShock4(pad.Bluetooth, (0, 0), color)] // some copies of the pad want motors and light together
            : [PadOutput.DualSense(pad.Bluetooth, null, null, Next(), releaseLight: true), PadOutput.DualSense(pad.Bluetooth, null, color, Next())];
        using var stop = new CancellationTokenSource(1000);
        try
        {
            using var d = Open(g.EventPath);
            foreach (var o in reports) if (!d.CanWrite || !d.WriteAsync(o, stop.Token).AsTask().GetAwaiter().GetResult()) return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return false; }
        colors[g.EventPath] = color; return true;
    }

    private int Next() => Interlocked.Increment(ref sequence);

    /// <summary>Short vibration on explicit request only, capped at <see cref="MaxRumbleMs"/> and always switched off in finally. False when the pad has none that we can drive.</summary>
    public async Task<bool> RumbleAsync(GamepadInfo g, ushort strong, ushort weak, int durationMs, CancellationToken ct)
    {
        durationMs = Math.Clamp(durationMs, 1, MaxRumbleMs);
        if (Slot(g.EventPath) is { } slot)
        {
            try { return source.XInputVibrate(slot, strong, weak) && await Wait(); }
            finally { source.XInputVibrate(slot, 0, 0); }
        }
        if (!pads.TryGetValue(g.EventPath, out var pad) || !IsPlayStation(pad)) return false;
        byte[] Report(ushort s, ushort w) => KindOf(pad) == Kind.DualShock4
            ? PadOutput.DualShock4(pad.Bluetooth, ((byte)(s >> 8), (byte)(w >> 8)), colors.TryGetValue(g.EventPath, out var c) ? c : null)
            : PadOutput.DualSense(pad.Bluetooth, ((byte)(s >> 8), (byte)(w >> 8)), null, Next());
        try
        {
            using var d = Open(g.EventPath);
            if (!d.CanWrite) return false;
            try { return await d.WriteAsync(Report(strong, weak), ct) && await Wait(); }
            finally { using var stop = new CancellationTokenSource(1000); await d.WriteAsync(Report(0, 0), stop.Token); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return false; }

        async Task<bool> Wait() { try { await Task.Delay(durationMs, ct); } catch (OperationCanceledException) { } return true; }
    }

    /// <summary>Windows waits in steps of about 15 ms unless asked; this asks for 4 ms while a pad is being polled.</summary>
    private sealed class FastTimer : IDisposable
    {
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
        public FastTimer() { if (OperatingSystem.IsWindows()) timeBeginPeriod(4); }
        public void Dispose() { if (OperatingSystem.IsWindows()) timeEndPeriod(4); }
    }
}
