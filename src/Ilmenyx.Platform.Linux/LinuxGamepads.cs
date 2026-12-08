// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using Ilmenyx.Core;
using Microsoft.Win32.SafeHandles;

namespace Ilmenyx.Platform.Linux;

/// <summary>File seam for gamepad discovery (tests use fixtures; never /dev).</summary>
public interface IGamepadFs
{
    string? ReadText(string path);
    IReadOnlyList<string> List(string dir);
    string? ResolveLink(string path);
    bool IsWritable(string path);
    void WriteText(string path, string text);
}

public sealed class GamepadFs : IGamepadFs
{
    public string? ReadText(string path)
    {
        try { return File.ReadAllText(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public IReadOnlyList<string> List(string dir)
    {
        try { return Directory.EnumerateFileSystemEntries(dir).Take(512).ToArray(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
    public string? ResolveLink(string path)
    {
        try { return new DirectoryInfo(path).ResolveLinkTarget(true)?.FullName; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }
    // Opening with FileMode.Open does not truncate or change the attribute.
    public bool IsWritable(string path)
    {
        try { using var s = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    public void WriteText(string path, string text) { using var s = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); s.Write(System.Text.Encoding.ASCII.GetBytes(text)); }
}

/// <summary>Decoded 24-byte (64-bit) struct input_event: timeval 16, type u16, code u16, value s32.</summary>
public readonly record struct InputEvent(ushort Type, ushort Code, int Value, long TimeUs = 0)
{
    public const int Size = 24;
    public static InputEvent Decode(ReadOnlySpan<byte> b) => new(BinaryPrimitives.ReadUInt16LittleEndian(b[16..]), BinaryPrimitives.ReadUInt16LittleEndian(b[18..]), BinaryPrimitives.ReadInt32LittleEndian(b[20..]),
        BinaryPrimitives.ReadInt64LittleEndian(b) * 1_000_000 + BinaryPrimitives.ReadInt64LittleEndian(b[8..]));
}

public readonly record struct AbsRange(int Value, int Min, int Max, int Flat);

/// <summary>
/// Folds evdev events into <see cref="GamepadState"/> (published on SYN_REPORT by the caller). Mapping assumptions:
/// ABS_X/Y left stick, ABS_RX/RY right stick, ABS_Z/RZ triggers (xpad, hid-playstation, and hid-sony since kernel 4.10).
/// Fallback only for old generic HID pads without ABS_RX/RY: ABS_Z/RZ is then the right stick and there are no analog triggers.
/// A missing ABS code keeps the axis null.
/// </summary>
public sealed class GamepadAccumulator
{
    public const ushort EvSyn = 0, EvKey = 1, EvAbs = 3;
    private readonly IReadOnlyDictionary<int, AbsRange> _ranges;
    private readonly bool _altRight;
    private readonly Dictionary<int, double> _axes = [];
    private readonly HashSet<string> _buttons = [];
    private int? _hatX, _hatY; private long _time;

    private readonly bool _xpadFace;

    /// <param name="xpadFace">xpad (Xbox pads) reports the X button (west) as 0x133 and Y (north) as 0x134, the reverse of hid-playstation's BTN_WEST/BTN_NORTH use.</param>
    public GamepadAccumulator(IReadOnlyDictionary<int, AbsRange> ranges, bool xpadFace = false)
    {
        _ranges = ranges; _xpadFace = xpadFace;
        _altRight = !ranges.ContainsKey(3) && !ranges.ContainsKey(4) && ranges.ContainsKey(2) && ranges.ContainsKey(5);
        foreach (var (code, r) in ranges) SetAbs(code, r.Value);
    }

    /// <summary>Applies an EVIOCGKEY bitmap (bit n of byte n/8 = key code n down) so buttons already held at start show up.</summary>
    public void ApplyKeyBitmap(ReadOnlySpan<byte> bitmap)
    {
        foreach (var code in ButtonNames.Keys)
            if (code / 8 < bitmap.Length) Apply(new InputEvent(EvKey, (ushort)code, (bitmap[code / 8] >> (code % 8)) & 1));
    }

    private static readonly Dictionary<int, string> ButtonNames = new()
    {
        [0x130] = GamepadButtons.South, [0x131] = GamepadButtons.East, [0x133] = GamepadButtons.North, [0x134] = GamepadButtons.West,
        [0x136] = GamepadButtons.L1, [0x137] = GamepadButtons.R1, [0x138] = GamepadButtons.L2, [0x139] = GamepadButtons.R2,
        [0x13a] = GamepadButtons.Select, [0x13b] = GamepadButtons.Start, [0x13c] = GamepadButtons.Guide,
        [0x13d] = GamepadButtons.L3, [0x13e] = GamepadButtons.R3,
        [0x220] = GamepadButtons.DPadUp, [0x221] = GamepadButtons.DPadDown, [0x222] = GamepadButtons.DPadLeft, [0x223] = GamepadButtons.DPadRight,
    };

    public void Apply(InputEvent e)
    {
        if (e.TimeUs > 0) _time = e.TimeUs;
        int code = _xpadFace && e.Code is 0x133 or 0x134 ? e.Code ^ 0x133 ^ 0x134 : e.Code;
        if (e.Type == EvKey && ButtonNames.TryGetValue(code, out var name)) { if (e.Value != 0) _buttons.Add(name); else _buttons.Remove(name); }
        else if (e.Type == EvAbs) SetAbs(e.Code, e.Value);
    }

    private void SetAbs(int code, int value)
    {
        if (code == 0x10) { _hatX = Math.Sign(value); return; }
        if (code == 0x11) { _hatY = Math.Sign(value); return; }
        if (!_ranges.TryGetValue(code, out var r)) return;
        bool trigger = !_altRight && code is 2 or 5;
        _axes[code] = trigger ? GamepadMath.NormalizeTrigger(value, r.Min, r.Max) : GamepadMath.Normalize(value, r.Min, r.Max, r.Flat);
    }

    private double? Axis(int code) => _axes.TryGetValue(code, out var v) ? v : null;

    public GamepadState Snapshot()
    {
        var b = new HashSet<string>(_buttons);
        if (_hatX is -1) b.Add(GamepadButtons.DPadLeft); else if (_hatX is 1) b.Add(GamepadButtons.DPadRight);
        if (_hatY is -1) b.Add(GamepadButtons.DPadUp); else if (_hatY is 1) b.Add(GamepadButtons.DPadDown);
        // ABS codes: X0 Y1 Z2 RX3 RY4 RZ5
        GamepadState s = _altRight
            ? new(Axis(0), Axis(1), Axis(2), Axis(5), null, null, _hatX, _hatY, b)
            : new(Axis(0), Axis(1), Axis(3), Axis(4), Axis(2), Axis(5), _hatX, _hatY, b);
        return s with { TimeUs = _time };
    }
}

public static class LinuxGamepads
{
    public const int MaxRumbleMs = 1000;
    private const int KeyBtnSouth = 0x130, AbsX = 0, AbsMtX = 0x35;

    // ---- discovery ----
    /// <summary><see cref="Enumerate"/> with the names the user gave (settings), so every screen lists the pad under the same name.</summary>
    public static IReadOnlyList<GamepadInfo> EnumerateNamed(IGamepadFs fs)
    {
        var names = IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).ControllerNames;
        return Enumerate(fs).Select(g => ControllerNames.Apply(g, names)).ToList();
    }

    public static IReadOnlyList<GamepadInfo> Enumerate(IGamepadFs fs, string procDevices = "/proc/bus/input/devices", string udevDir = "/run/udev/data")
    {
        string? text = fs.ReadText(procDevices);
        if (text is null) return [];
        var list = new List<GamepadInfo>(); var siblings = new List<Sibling>(); var uniqs = new Dictionary<GamepadInfo, string>();
        foreach (var block in text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var info = ParseBlock(block, fs, udevDir, out var sibling, out string uniq);
            if (info is not null) { list.Add(info); uniqs[info] = uniq; } else if (sibling is not null) siblings.Add(sibling);
        }
        return Dedupe(list, uniqs).Select(g => Link(g, siblings)).ToList();
    }

    /// <summary>A touchpad or motion-sensors node that belongs to a pad (same vendor/product and the same uniq, or the same phys when there is no uniq).</summary>
    private sealed record Sibling(bool Touchpad, int Vid, int Pid, string Uniq, string Phys, string Path);

    private static GamepadInfo Link(GamepadInfo g, List<Sibling> siblings)
    {
        // Id is vid:pid:uniq-or-phys, so the stable part tells which siblings match.
        string? Find(bool touchpad) => siblings.FirstOrDefault(s => s.Touchpad == touchpad && s.Vid == g.Vid && s.Pid == g.Pid && g.Id.EndsWith(":" + (s.Uniq.Length > 0 ? s.Uniq : s.Phys), StringComparison.Ordinal))?.Path;
        return g with { TouchpadPath = Find(true), MotionPath = Find(false) };
    }

    /// <summary>One card per physical pad: nodes with the same (vid, pid, uniq) collapse to the lowest event number (uniq empty = not comparable, kept).</summary>
    private static IEnumerable<GamepadInfo> Dedupe(List<GamepadInfo> list, Dictionary<GamepadInfo, string> uniqs)
    {
        static int Num(GamepadInfo g) => int.TryParse(Path.GetFileName(g.EventPath).AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue;
        var lowest = list.Where(g => uniqs[g].Length > 0).GroupBy(g => (g.Vid, g.Pid, uniqs[g])).ToDictionary(x => x.Key, x => x.MinBy(Num)!);
        return list.Where(g => uniqs[g].Length == 0 || ReferenceEquals(lowest[(g.Vid, g.Pid, uniqs[g])], g));
    }

    private static GamepadInfo? ParseBlock(string block, IGamepadFs fs, string udevDir, out Sibling? sibling, out string uniq)
    {
        sibling = null; uniq = "";
        string name = "", phys = "", handlers = ""; int bus = 0, vid = 0, pid = 0; string key = "", abs = "";
        foreach (var line in block.Split('\n'))
        {
            if (line.Length < 3) continue;
            string body = line[3..];
            switch (line[0])
            {
                case 'I': bus = Hex(Field(body, "Bus")); vid = Hex(Field(body, "Vendor")); pid = Hex(Field(body, "Product")); break;
                case 'N': name = Field(body, "Name").Trim('"'); break;
                case 'P': phys = Field(body, "Phys"); break;
                case 'U': uniq = Field(body, "Uniq"); break;
                case 'H': handlers = Field(body, "Handlers"); break;
                case 'B': if (body.StartsWith("KEY=", StringComparison.Ordinal)) key = body[4..]; else if (body.StartsWith("ABS=", StringComparison.Ordinal)) abs = body[4..]; break;
            }
        }
        if (phys == Uinput.VirtualPhys) return null; // Ilmenyx's own virtual pad/keyboard: never a card
        string? ev = handlers.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(h => h.StartsWith("event", StringComparison.Ordinal));
        if (ev is null || !int.TryParse(ev.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return null;
        // Gamepad = BTN_SOUTH + ABS_X. The DualSense/DS4 motion-sensor and touchpad siblings are not pads, but are linked to theirs (see Link).
        if (!HasBit(key, KeyBtnSouth) || !HasBit(abs, AbsX))
        {
            bool touch = name.EndsWith("Touchpad", StringComparison.Ordinal) && HasBit(abs, AbsMtX) && HasBit(abs, AbsMtX + 1);
            bool motion = (name.EndsWith("Motion Sensors", StringComparison.Ordinal) || name.EndsWith("(IMU)", StringComparison.Ordinal)) && HasBit(abs, AbsX) && HasBit(abs, 3);
            if (touch || motion) sibling = new(touch, vid, pid, uniq, phys, $"/dev/input/{ev}");
            return null;
        }
        // When udev data exists it must agree (ID_INPUT_JOYSTICK=1); absent data falls back to the bitmaps.
        string? udev = fs.ReadText($"{udevDir}/c13:{64 + n}");
        if (udev is not null && !udev.Split('\n').Contains("E:ID_INPUT_JOYSTICK=1")) return null;
        string stable = uniq.Length > 0 ? uniq : phys;
        var busKind = bus == 3 ? GamepadBus.Usb : bus == 5 ? GamepadBus.Bluetooth : GamepadBus.Other;
        return new($"{vid:x4}:{pid:x4}:{stable}", name, vid, pid, busKind, GamepadInfo.FamilyFor(vid), $"/dev/input/{ev}");
    }

    private static string Field(string body, string field)
    {
        int i = body.IndexOf(field + "=", StringComparison.Ordinal);
        if (i < 0) return "";
        string rest = body[(i + field.Length + 1)..];
        if (field is "Name") return rest;
        return field is "Handlers" or "Phys" or "Uniq" ? rest.Trim() : rest.Split(' ')[0];
    }
    private static int Hex(string s) => int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>Bit test on a /proc bitmap: space-separated 64-bit hex words, most significant first.</summary>
    public static bool HasBit(string bitmap, int bit)
    {
        var words = bitmap.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int idx = words.Length - 1 - bit / 64;
        return idx >= 0 && idx < words.Length && ulong.TryParse(words[idx], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong w) && (w >> (bit % 64) & 1) == 1;
    }

    // ---- battery / light (sysfs) ----
    private static string? EventReal(IGamepadFs fs, GamepadInfo g) => fs.ResolveLink("/sys/class/input/" + Path.GetFileName(g.EventPath));

    /// <summary>True when the sysfs entry (battery or led) hangs under an ancestor device of the controller's event node.</summary>
    private static bool Belongs(IGamepadFs fs, GamepadInfo g, string entry, string marker, string? mac)
    {
        if (mac is { Length: > 0 } && Path.GetFileName(entry).Contains(mac, StringComparison.OrdinalIgnoreCase)) return true;
        string? real = fs.ResolveLink(entry), ev = EventReal(fs, g);
        int i = real?.IndexOf(marker, StringComparison.Ordinal) ?? -1;
        return real is not null && ev is not null && i > 0 && ev.StartsWith(real[..i] + "/", StringComparison.Ordinal);
    }
    private static string? MacFromId(GamepadInfo g) { var parts = g.Id.Split(':', 3); return parts.Length == 3 && parts[2].Count(c => c == ':') == 5 ? parts[2] : null; }

    public static GamepadBattery? ReadBattery(IGamepadFs fs, GamepadInfo g, string root = "/sys/class/power_supply")
    {
        foreach (var dir in fs.List(root))
        {
            if (fs.ReadText(dir + "/scope")?.Trim() != "Device") continue;
            if (!Belongs(fs, g, dir, "/power_supply/", MacFromId(g))) continue;
            string? cap = fs.ReadText(dir + "/capacity")?.Trim();
            int? pct = int.TryParse(cap, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p <= 100 ? p : null;
            string? status = fs.ReadText(dir + "/status")?.Trim();
            return new(pct, string.IsNullOrEmpty(status) ? null : status);
        }
        return null;
    }

    private static string? LightFile(IGamepadFs fs, GamepadInfo g, string root)
    {
        foreach (var dir in fs.List(root))
        {
            string leaf = Path.GetFileName(dir);
            if (!leaf.Contains(":rgb:indicator", StringComparison.Ordinal)) continue;
            if (Belongs(fs, g, dir, "/leds/", null)) return dir + "/multi_intensity";
        }
        return null;
    }

    /// <summary>Split red/green/blue LEDs (DualShock 4 on hid-playstation): <c>input&lt;N&gt;:red|green|blue</c>, N being the pad's own input device (the folder above its event node). Returns the three led folders, or null.</summary>
    private static string[]? SplitLeds(IGamepadFs fs, GamepadInfo g, string root)
    {
        string? input = EventReal(fs, g)?.Split('/').Reverse().FirstOrDefault(x => x.Length > 5 && x.StartsWith("input", StringComparison.Ordinal) && x[5..].All(char.IsAsciiDigit));
        if (input is null) return null;
        var list = fs.List(root);
        var dirs = new[] { "red", "green", "blue" }.Select(c => root + "/" + input + ":" + c).ToArray();
        return dirs.All(list.Contains) ? dirs : null;
    }

    private static int MaxBrightness(IGamepadFs fs, string dir) => int.TryParse(fs.ReadText(dir + "/max_brightness")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int m) && m > 0 ? m : 255;

    /// <summary>Pad light: the multicolor LED (DualSense) or the three split LEDs (DualShock 4), values scaled to 0..255; CanWrite only when every file is writable by the user.</summary>
    public static GamepadLight? ReadLight(IGamepadFs fs, GamepadInfo g, string root = "/sys/class/leds")
    {
        string? file = LightFile(fs, g, root);
        if (file is null && SplitLeds(fs, g, root) is { } dirs)
        {
            var v = new int[3];
            for (int i = 0; i < 3; i++)
                if (!int.TryParse(fs.ReadText(dirs[i] + "/brightness")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int b)) return null;
                else v[i] = Math.Clamp((int)Math.Round(b * 255.0 / MaxBrightness(fs, dirs[i])), 0, 255);
            return new(v[0], v[1], v[2], dirs.All(d => fs.IsWritable(d + "/brightness")));
        }
        var parts = file is null ? null : fs.ReadText(file)?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not { Length: 3 } || !parts.All(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _))) return null;
        return new(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture), fs.IsWritable(file!));
    }

    /// <summary>Writes only when the file(s) are writable by the user (no sudo/pkexec). Returns false otherwise.</summary>
    public static bool SetLight(IGamepadFs fs, GamepadInfo g, int r, int gr, int b, string root = "/sys/class/leds")
    {
        string? file = LightFile(fs, g, root);
        try
        {
            if (file is null && SplitLeds(fs, g, root) is { } dirs)
            {
                if (!dirs.All(d => fs.IsWritable(d + "/brightness"))) return false;
                var v = new[] { r, gr, b };
                for (int i = 0; i < 3; i++) fs.WriteText(dirs[i] + "/brightness", (Math.Clamp(v[i], 0, 255) * MaxBrightness(fs, dirs[i]) / 255).ToString(CultureInfo.InvariantCulture));
                return true;
            }
            if (file is null || !fs.IsWritable(file)) return false;
            fs.WriteText(file, string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(r, 0, 255)} {Math.Clamp(gr, 0, 255)} {Math.Clamp(b, 0, 255)}")); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- device access (never called by tests) ----
    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)] internal static extern unsafe int IoctlPtr(int fd, nuint request, byte* arg);
    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)] internal static extern int IoctlInt(int fd, nuint request, nint arg);
    [DllImport("libc", SetLastError = true)] internal static extern unsafe nint read(int fd, byte* buf, nuint count);
    [DllImport("libc", SetLastError = true)] internal static extern unsafe nint write(int fd, byte* buf, nuint count);
    [DllImport("libc", SetLastError = true)] internal static extern unsafe int poll(PollFd* fds, ulong n, int timeoutMs);
    [StructLayout(LayoutKind.Sequential)] internal struct PollFd { public int Fd; public short Events, Revents; }

    internal static nuint IoctlCode(uint dir, int size, int nr) => (nuint)((dir << 30) | ((uint)size << 16) | ('E' << 8) | (uint)nr);

    internal static unsafe Dictionary<int, AbsRange> ReadRanges(int fd)
    {
        var ranges = new Dictionary<int, AbsRange>();
        Span<int> info = stackalloc int[6]; // value, min, max, fuzz, flat, resolution
        foreach (int code in new[] { 0, 1, 2, 3, 4, 5, 0x10, 0x11 }) // sticks, triggers and hat (EVIOCGABS also gives the current value)
            fixed (int* p = info)
                if (IoctlPtr(fd, IoctlCode(2, 24, 0x40 + code), (byte*)p) == 0 && info[2] > info[1]) ranges[code] = new(info[0], info[1], info[2], info[4]);
        return ranges;
    }

    /// <summary>poll + read loop over one evdev fd until cancelled or the device goes away (error/hangup/EOF). Read-only, no grab.</summary>
    private static unsafe void Loop(int fd, Action<InputEvent> onEvent, CancellationToken ct)
    {
        var buf = new byte[InputEvent.Size * 64];
        fixed (byte* bp = buf)
            while (!ct.IsCancellationRequested)
            {
                var pfd = new PollFd { Fd = fd, Events = 1 };
                int pr = poll(&pfd, 1, 200);
                if (pr == 0) continue;
                if (pr < 0 || (pfd.Revents & ~1) != 0) break; // error or hangup (unplugged)
                nint n = read(fd, bp, (nuint)buf.Length);
                if (n <= 0) break;
                for (int o = 0; o + InputEvent.Size <= n; o += InputEvent.Size) onEvent(InputEvent.Decode(buf.AsSpan(o, InputEvent.Size)));
            }
    }

    /// <summary>Read-only loop: calls <paramref name="onState"/> on each SYN_REPORT until cancelled or the device goes away. No grab.</summary>
    public static Task RunAsync(GamepadInfo g, Action<GamepadState> onState, CancellationToken ct) => Task.Run(() =>
    {
        using SafeFileHandle h = File.OpenHandle(g.EventPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int fd = (int)h.DangerousGetHandle();
        var acc = new GamepadAccumulator(ReadRanges(fd), g.Family == GamepadFamily.Xbox);
        var keys = new byte[96]; // EVIOCGKEY: KEY_MAX 0x2ff -> 96 bytes
        unsafe { fixed (byte* kp = keys) if (IoctlPtr(fd, IoctlCode(2, keys.Length, 0x18), kp) == 0) acc.ApplyKeyBitmap(keys); }
        Loop(fd, e => { if (e.Type == GamepadAccumulator.EvSyn && e.Code == 0) { acc.Apply(e); onState(acc.Snapshot()); } else acc.Apply(e); }, ct);
    }, ct);

    private static unsafe Dictionary<int, int[]> ReadAbs(int fd, params int[] codes)
    {
        var d = new Dictionary<int, int[]>(); var info = new int[6]; // value, min, max, fuzz, flat, resolution
        foreach (int code in codes) fixed (int* p = info) if (IoctlPtr(fd, IoctlCode(2, 24, 0x40 + code), (byte*)p) == 0) d[code] = (int[])info.Clone();
        return d;
    }

    /// <summary>Read-only loop over the pad's touchpad node (<see cref="GamepadInfo.TouchpadPath"/>): <paramref name="onTouch"/> on each SYN_REPORT. No grab.</summary>
    public static Task RunTouchpadAsync(string path, Action<TouchpadState> onTouch, CancellationToken ct) => Task.Run(() =>
    {
        using SafeFileHandle h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int fd = (int)h.DangerousGetHandle();
        var abs = ReadAbs(fd, TouchpadAccumulator.AbsMtX, TouchpadAccumulator.AbsMtY);
        if (!abs.TryGetValue(TouchpadAccumulator.AbsMtX, out var x) || !abs.TryGetValue(TouchpadAccumulator.AbsMtY, out var y)) return;
        var acc = new TouchpadAccumulator(x[1], x[2], y[1], y[2]);
        Loop(fd, e => { acc.Apply(e); if (e.Type == GamepadAccumulator.EvSyn && e.Code == 0) onTouch(acc.Snapshot()); }, ct);
    }, ct);

    /// <summary>Read-only loop over the pad's motion sensors node (<see cref="GamepadInfo.MotionPath"/>): <paramref name="onSample"/> on each SYN_REPORT. No grab.</summary>
    public static Task RunMotionAsync(string path, Action<MotionSample> onSample, CancellationToken ct) => Task.Run(() =>
    {
        using SafeFileHandle h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int fd = (int)h.DangerousGetHandle();
        var abs = ReadAbs(fd, 0, 1, 2, 3, 4, 5);
        if (abs.Count < 6) return;
        var acc = new MotionAccumulator(abs.ToDictionary(kv => kv.Key, kv => (double)kv.Value[5]));
        Loop(fd, e => { acc.Apply(e); if (e.Type == GamepadAccumulator.EvSyn && e.Code == 0) onSample(acc.Snapshot()); }, ct);
    }, ct);

    /// <summary>
    /// Short FF_RUMBLE on explicit request only. struct ff_effect is 48 bytes on 64-bit (rumble union at offset 16); other layouts return false.
    /// Duration is capped at <see cref="MaxRumbleMs"/>; the effect is removed in finally.
    /// </summary>
    public static async Task<bool> RumbleAsync(GamepadInfo g, ushort strong, ushort weak, int durationMs, CancellationToken ct)
    {
        if (!Environment.Is64BitProcess || !OperatingSystem.IsLinux()) return false;
        durationMs = Math.Clamp(durationMs, 1, MaxRumbleMs);
        SafeFileHandle h;
        try { h = File.OpenHandle(g.EventPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        using (h)
        {
            int fd = (int)h.DangerousGetHandle(), id = -1;
            try
            {
                var eff = new byte[48];
                BinaryPrimitives.WriteUInt16LittleEndian(eff, 0x50); // FF_RUMBLE
                BinaryPrimitives.WriteInt16LittleEndian(eff.AsSpan(2), -1);
                BinaryPrimitives.WriteUInt16LittleEndian(eff.AsSpan(10), (ushort)durationMs); // replay.length
                BinaryPrimitives.WriteUInt16LittleEndian(eff.AsSpan(16), strong);
                BinaryPrimitives.WriteUInt16LittleEndian(eff.AsSpan(18), weak);
                unsafe { fixed (byte* p = eff) if (IoctlPtr(fd, IoctlCode(1, 48, 0x80), p) != 0) return false; }
                id = BinaryPrimitives.ReadInt16LittleEndian(eff.AsSpan(2));
                var play = new byte[InputEvent.Size];
                BinaryPrimitives.WriteUInt16LittleEndian(play.AsSpan(16), 0x15); // EV_FF
                BinaryPrimitives.WriteUInt16LittleEndian(play.AsSpan(18), (ushort)id);
                BinaryPrimitives.WriteInt32LittleEndian(play.AsSpan(20), 1);
                unsafe { fixed (byte* p = play) if (write(fd, p, (nuint)play.Length) != play.Length) return false; }
                try { await Task.Delay(durationMs, ct); } catch (OperationCanceledException) { }
                return true;
            }
            finally { if (id >= 0) IoctlInt(fd, IoctlCode(1, 4, 0x81), id); }
        }
    }
}

/// <summary>Folds a touchpad node's events into <see cref="TouchpadState"/>: multi-touch slots (the first two), tracking id -1 = finger up, BTN_LEFT = click.</summary>
public sealed class TouchpadAccumulator(int minX, int maxX, int minY, int maxY)
{
    public const int AbsMtSlot = 0x2f, AbsMtX = 0x35, AbsMtY = 0x36, AbsMtTracking = 0x39, BtnLeft = 0x110, MaxSlots = 2;
    private readonly bool[] _down = new bool[MaxSlots]; private readonly int[] _x = new int[MaxSlots], _y = new int[MaxSlots];
    private int _slot; private bool _click;

    public void Apply(InputEvent e)
    {
        if (e.Type == GamepadAccumulator.EvKey && e.Code == BtnLeft) { _click = e.Value != 0; return; }
        if (e.Type != GamepadAccumulator.EvAbs) return;
        if (e.Code == AbsMtSlot) { _slot = e.Value; return; }
        if ((uint)_slot >= MaxSlots) return;
        switch (e.Code)
        {
            case AbsMtTracking: _down[_slot] = e.Value >= 0; break;
            case AbsMtX: _x[_slot] = e.Value; break;
            case AbsMtY: _y[_slot] = e.Value; break;
        }
    }

    public TouchpadState Snapshot()
    {
        var t = new List<(double, double)>();
        for (int i = 0; i < MaxSlots; i++) if (_down[i]) t.Add((Unit(_x[i], minX, maxX), Unit(_y[i], minY, maxY)));
        return new(t, _click);
    }

    private static double Unit(int v, int min, int max) => max <= min ? 0.5 : Math.Clamp((v - min) / (double)(max - min), 0, 1);
}

/// <summary>Folds a motion-sensors node's events into <see cref="MotionSample"/>: ABS_X/Y/Z accelerometer, ABS_RX/RY/RZ gyroscope (raw / resolution = deg/s; without resolution the raw value).</summary>
public sealed class MotionAccumulator(IReadOnlyDictionary<int, double> resolution)
{
    private readonly double[] _v = new double[6]; private long _time;

    public void Apply(InputEvent e)
    {
        if (e.TimeUs > 0) _time = e.TimeUs;
        if (e.Type == GamepadAccumulator.EvAbs && e.Code <= 5) _v[e.Code] = e.Value;
    }

    private double Scale(int code) => resolution.TryGetValue(code, out var r) && r > 0 ? _v[code] / r : _v[code];

    public MotionSample Snapshot() => new(_time, Scale(0), Scale(1), Scale(2), Scale(3), Scale(4), Scale(5));
}
