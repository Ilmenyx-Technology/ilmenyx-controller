// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>What one input report says. Touch, Motion and Battery are null when this report (or this pad) does not carry them.</summary>
public sealed record PadReport(GamepadState State, TouchpadState? Touch = null, MotionSample? Motion = null, GamepadBattery? Battery = null);

/// <summary>
/// Raw input reports to <see cref="GamepadState"/>, with no I/O. Conventions of Core: sticks -1..1 with positive = right/down, triggers 0..1, buttons by position.
/// Byte positions follow what the Linux drivers hid-playstation and hid-nintendo document. A short, damaged or unknown report gives null.
/// Windows pads every report of a device to its longest one, so on Bluetooth the length does not tell the short report from the full one: the report id and the bus do.
/// </summary>
public static class PadParsers
{
    // ---- XInput ----

    /// <summary>XINPUT_STATE: packet number (4 bytes), buttons, two triggers, four signed axes (Y up, inverted here).</summary>
    public static GamepadState? XInput(ReadOnlySpan<byte> s, long nowUs)
    {
        if (s.Length < 16) return null;
        int b = BinaryPrimitives.ReadUInt16LittleEndian(s[4..]);
        var set = new HashSet<string>();
        foreach (var (bit, name) in XInputButtons) if ((b & bit) != 0) set.Add(name);
        static double Axis(ReadOnlySpan<byte> v, int sign) => GamepadMath.Normalize(sign * BinaryPrimitives.ReadInt16LittleEndian(v), -32767, 32767, 128);
        return new(Axis(s[8..], 1), Axis(s[10..], -1), Axis(s[12..], 1), Axis(s[14..], -1), s[6] / 255.0, s[7] / 255.0,
            ((b & 8) != 0 ? 1 : 0) - ((b & 4) != 0 ? 1 : 0), ((b & 2) != 0 ? 1 : 0) - ((b & 1) != 0 ? 1 : 0), set) { TimeUs = nowUs };
    }

    private static readonly (int Bit, string Name)[] XInputButtons =
    [
        (0x1, GamepadButtons.DPadUp), (0x2, GamepadButtons.DPadDown), (0x4, GamepadButtons.DPadLeft), (0x8, GamepadButtons.DPadRight),
        (0x10, GamepadButtons.Start), (0x20, GamepadButtons.Select), (0x40, GamepadButtons.L3), (0x80, GamepadButtons.R3),
        (0x100, GamepadButtons.L1), (0x200, GamepadButtons.R1), (0x400, GamepadButtons.Guide),
        (0x1000, GamepadButtons.South), (0x2000, GamepadButtons.East), (0x4000, GamepadButtons.West), (0x8000, GamepadButtons.North),
    ];

    /// <summary>XInputGetBatteryInformation: types 2 and 3 are batteries (1 = cable, 0 and 255 = nothing known), level 0..3.</summary>
    public static GamepadBattery? XInputBattery(int type, int level) => type is 2 or 3 && level is >= 0 and <= 3 ? Level(level == 3 ? 4 : level, "Discharging") : null;

    /// <summary>Pads that only report a level (empty, low, medium, high, full): a representative percentage, marked as approximate. "Low" is 15 so that the low-battery alert fires.</summary>
    private static GamepadBattery Level(int level, string status) => new(new[] { 5, 15, 50, 75, 100 }[level], status) { Approximate = true };

    // ---- PlayStation ----

    /// <summary>DualShock 4. USB: report 0x01, 64 bytes. Bluetooth: 0x11 (two more header bytes, CRC at the end) or, until a feature report is read, the short 0x01.</summary>
    /// <param name="dongle">The USB wireless adapter keeps reporting without a pad and says so in a status bit.</param>
    public static PadReport? DualShock4(ReadOnlySpan<byte> d, bool bluetooth, long nowUs, bool dongle = false)
    {
        if (bluetooth && d.Length >= 10 && d[0] == 0x01) return Short(d, nowUs);
        int at = bluetooth ? 3 : 1;
        if (bluetooth ? d.Length < 78 || d[0] != 0x11 || !CrcMatches(d[..78]) : d.Length < 64 || d[0] != 0x01) return null;
        var c = d[at..];
        if (dongle && (c[30] & 0x04) != 0) return null;
        int touches = c[32];
        if (touches > (bluetooth ? 4 : 3)) return null;
        var state = PlayStation(c[0], c[1], c[2], c[3], c[7], c[8], c.Slice(4, 3), nowUs);
        var touch = touches == 0 ? null : Touch(c.Slice(33 + (touches - 1) * 9 + 1, 8), 1920, 942, (c[6] & 0x02) != 0); // the last touch frame is the newest
        int level = c[29] & 0x0F; bool cable = (c[29] & 0x10) != 0;
        GamepadBattery? battery = level < 10 ? new(level * 10 + 5, cable ? "Charging" : "Discharging") : !cable ? new(100, "Discharging") : level == 10 ? new(100, "Charging") : level == 11 ? new(100, "Full") : null;
        return new(state, touch, Motion(c.Slice(12, 12), nowUs), battery);
    }

    /// <summary>DualSense and DualSense Edge. USB: report 0x01, 64 bytes. Bluetooth: 0x31 (one more header byte, CRC at the end) or the short 0x01.</summary>
    public static PadReport? DualSense(ReadOnlySpan<byte> d, bool bluetooth, long nowUs)
    {
        if (bluetooth && d.Length >= 10 && d[0] == 0x01) return Short(d, nowUs);
        if (bluetooth ? d.Length < 78 || d[0] != 0x31 || !CrcMatches(d[..78]) : d.Length < 64 || d[0] != 0x01) return null;
        var c = d[(bluetooth ? 2 : 1)..];
        var state = PlayStation(c[0], c[1], c[2], c[3], c[4], c[5], c.Slice(7, 3), nowUs);
        int level = Math.Min((c[52] & 0x0F) * 10 + 5, 100);
        GamepadBattery? battery = (c[52] >> 4) switch { 0 => new(level, "Discharging"), 1 => new(level, "Charging"), 2 => new(100, "Full"), 0xA or 0xB => new(null, "Not charging"), _ => null };
        return new(state, Touch(c.Slice(32, 8), 1920, 1080, (c[9] & 0x02) != 0), Motion(c.Slice(15, 12), nowUs), battery);
    }

    private static PadReport Short(ReadOnlySpan<byte> d, long nowUs) => new(PlayStation(d[1], d[2], d[3], d[4], d[8], d[9], d.Slice(5, 3), nowUs));

    private static GamepadState PlayStation(byte lx, byte ly, byte rx, byte ry, byte l2, byte r2, ReadOnlySpan<byte> b, long nowUs)
    {
        var (hx, hy) = Hat(b[0] & 0x0F);
        var set = new HashSet<string>(); AddHat(set, hx, hy);
        for (int i = 0; i < 4; i++) if ((b[0] >> (4 + i) & 1) != 0) set.Add(PsFace[i]);
        for (int i = 0; i < 8; i++) if ((b[1] >> i & 1) != 0) set.Add(PsRest[i]);
        if ((b[2] & 1) != 0) set.Add(GamepadButtons.Guide);
        static double A(byte v) => GamepadMath.Normalize(v, 0, 255, 0.5); // the centre is 127.5: both 127 and 128 are rest
        return new(A(lx), A(ly), A(rx), A(ry), l2 / 255.0, r2 / 255.0, hx, hy, set) { TimeUs = nowUs };
    }
    private static readonly string[] PsFace = [GamepadButtons.West, GamepadButtons.South, GamepadButtons.East, GamepadButtons.North],
        PsRest = [GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.L2, GamepadButtons.R2, GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.L3, GamepadButtons.R3];

    private static TouchpadState Touch(ReadOnlySpan<byte> p, int width, int height, bool click)
    {
        var t = new List<(double, double)>();
        for (int i = 0; i < 8; i += 4)
            if ((p[i] & 0x80) == 0) t.Add((Math.Clamp((p[i + 1] | (p[i + 2] & 0x0F) << 8) / (width - 1.0), 0, 1), Math.Clamp((p[i + 2] >> 4 | p[i + 3] << 4) / (height - 1.0), 0, 1)));
        return new(t, click);
    }

    // shortcut: nominal scales (gyro 1/16 deg/s, accelerometer 1/8192 g) instead of the factory calibration of each pad; read its feature report if the tilt drifts on a real one.
    private static MotionSample Motion(ReadOnlySpan<byte> m, long nowUs)
    {
        static double V(ReadOnlySpan<byte> m, int i) => BinaryPrimitives.ReadInt16LittleEndian(m[(i * 2)..]);
        return new(nowUs, V(m, 3) / 8192, V(m, 4) / 8192, V(m, 5) / 8192, V(m, 0) / 16, V(m, 1) / 16, V(m, 2) / 16);
    }

    /// <summary>Hat 0..7 clockwise from up; anything else is centre. Y positive = down.</summary>
    private static (int X, int Y) Hat(int v) => v switch { 0 => (0, -1), 1 => (1, -1), 2 => (1, 0), 3 => (1, 1), 4 => (0, 1), 5 => (-1, 1), 6 => (-1, 0), 7 => (-1, -1), _ => (0, 0) };
    private static void AddHat(HashSet<string> set, int x, int y)
    {
        if (x < 0) set.Add(GamepadButtons.DPadLeft); else if (x > 0) set.Add(GamepadButtons.DPadRight);
        if (y < 0) set.Add(GamepadButtons.DPadUp); else if (y > 0) set.Add(GamepadButtons.DPadDown);
    }

    /// <summary>CRC-32 (the common reflected one) of the Bluetooth HID header byte followed by the report: 0xA1 for input, 0xA2 for output.</summary>
    public static uint Crc(byte header, ReadOnlySpan<byte> data)
    {
        static uint Step(uint c, byte b) { c ^= b; for (int i = 0; i < 8; i++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; return c; }
        uint crc = Step(uint.MaxValue, header);
        foreach (byte b in data) crc = Step(crc, b);
        return ~crc;
    }
    private static bool CrcMatches(ReadOnlySpan<byte> d) => Crc(0xA1, d[..^4]) == BinaryPrimitives.ReadUInt32LittleEndian(d[^4..]);

    // ---- Switch Pro ----

    /// <summary>Switch Pro Controller: the full 0x30 report (USB after the handshake) and the simple 0x3F one (Bluetooth). Its triggers are plain buttons.</summary>
    public static PadReport? SwitchPro(ReadOnlySpan<byte> d, long nowUs)
    {
        if (d.Length >= 12 && d[0] == 0x3F)
        {
            var (hx, hy) = Hat(d[3]);
            var set = new HashSet<string>(); AddHat(set, hx, hy);
            for (int i = 0; i < 8; i++) if ((d[1] >> i & 1) != 0) set.Add(SwitchSimple0[i]);
            for (int i = 0; i < 5; i++) if ((d[2] >> i & 1) != 0) set.Add(SwitchSimple1[i]);
            static double A(ReadOnlySpan<byte> v) => GamepadMath.Normalize(BinaryPrimitives.ReadUInt16LittleEndian(v), 0, 65535, 0.5);
            return new(new(A(d[4..]), A(d[6..]), A(d[8..]), A(d[10..]), null, null, hx, hy, set) { TimeUs = nowUs });
        }
        if (d.Length < 12 || d[0] != 0x30) return null;
        int b = d[3] | d[4] << 8 | d[5] << 16;
        var full = new HashSet<string>();
        foreach (var (bit, name) in SwitchFull) if ((b >> bit & 1) != 0) full.Add(name);
        // shortcut: the driver's default stick calibration (500..2000..3500) instead of the one stored in the pad; read it from the pad if real sticks rest off centre.
        static double S(int raw, int sign) => sign * GamepadMath.Normalize(raw, 500, 3500);
        static (int X, int Y) Pair(ReadOnlySpan<byte> v) => (v[0] | (v[1] & 0x0F) << 8, v[1] >> 4 | v[2] << 4);
        var l = Pair(d[6..]); var r = Pair(d[9..]);
        int dx = (full.Contains(GamepadButtons.DPadRight) ? 1 : 0) - (full.Contains(GamepadButtons.DPadLeft) ? 1 : 0), dy = (full.Contains(GamepadButtons.DPadDown) ? 1 : 0) - (full.Contains(GamepadButtons.DPadUp) ? 1 : 0);
        int level = d[2] >> 5;
        return new(new(S(l.X, 1), S(l.Y, -1), S(r.X, 1), S(r.Y, -1), null, null, dx, dy, full) { TimeUs = nowUs }, Battery: level > 4 ? null : Level(level, (d[2] & 0x10) != 0 ? "Charging" : "Discharging"));
    }
    private static readonly (int Bit, string Name)[] SwitchFull =
    [
        (0, GamepadButtons.West), (1, GamepadButtons.North), (2, GamepadButtons.South), (3, GamepadButtons.East), (6, GamepadButtons.R1), (7, GamepadButtons.R2),
        (8, GamepadButtons.Select), (9, GamepadButtons.Start), (10, GamepadButtons.R3), (11, GamepadButtons.L3), (12, GamepadButtons.Guide),
        (16, GamepadButtons.DPadDown), (17, GamepadButtons.DPadUp), (18, GamepadButtons.DPadRight), (19, GamepadButtons.DPadLeft), (22, GamepadButtons.L1), (23, GamepadButtons.L2),
    ];
    private static readonly string[] SwitchSimple0 = [GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.L2, GamepadButtons.R2],
        SwitchSimple1 = [GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.L3, GamepadButtons.R3, GamepadButtons.Guide];

    // ---- any other HID pad ----

    private const int Desktop = 1, Simulation = 2, ButtonPage = 9, X = 0x30, Y = 0x31, Z = 0x32, Rx = 0x33, Ry = 0x34, Rz = 0x35, HatSwitch = 0x39, Accelerator = 0xC4, Brake = 0xC5;

    // shortcut: HID does not say which button is which, so this is the order of most DirectInput pads (Sony and Logitech style); a pad with another order needs its own table.
    private static readonly string[] GenericButtons =
    [
        GamepadButtons.West, GamepadButtons.South, GamepadButtons.East, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.L2, GamepadButtons.R2,
        GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.L3, GamepadButtons.R3, GamepadButtons.Guide,
    ];

    /// <summary>
    /// A pad with no parser of its own, from where its descriptor puts each control. Z/Rz are the right stick, unless the pad also has Rx/Ry: then those are the stick and Z/Rz the triggers.
    /// Missing axes stay null.
    /// </summary>
    public static PadReport? Generic(IReadOnlyList<HidField> layout, ReadOnlySpan<byte> d, long nowUs)
    {
        if (d.Length == 0) return null;
        var value = new Dictionary<(int, int), (int Raw, HidField Field)>();
        foreach (var f in layout)
        {
            if (f.ReportId != 0 && f.ReportId != d[0]) continue;
            if (f.Bit + f.Bits > d.Length * 8) return null;
            value[(f.Page, f.Usage)] = (f.Read(d), f);
        }
        if (value.Count == 0) return null;
        double? Stick(int usage) => value.TryGetValue((Desktop, usage), out var v) ? GamepadMath.Normalize(v.Raw, v.Field.Min, v.Field.Max, 0.5) : null;
        double? Trigger(int page, int usage) => value.TryGetValue((page, usage), out var v) ? GamepadMath.NormalizeTrigger(v.Raw, v.Field.Min, v.Field.Max) : null;
        bool rxry = value.ContainsKey((Desktop, Rx)) && value.ContainsKey((Desktop, Ry)), zrz = value.ContainsKey((Desktop, Z)) && value.ContainsKey((Desktop, Rz));
        var set = new HashSet<string>();
        for (int i = 0; i < GenericButtons.Length; i++) if (value.TryGetValue((ButtonPage, i + 1), out var b) && b.Raw != 0) set.Add(GenericButtons[i]);
        int? dx = null, dy = null;
        if (value.TryGetValue((Desktop, HatSwitch), out var hat))
        {
            int step = hat.Raw - hat.Field.Min, count = hat.Field.Max - hat.Field.Min + 1;
            (dx, dy) = Hat(step < 0 || step >= count ? -1 : count == 4 ? step * 2 : step);
            AddHat(set, dx.Value, dy.Value);
        }
        return new(new(Stick(X), Stick(Y), rxry ? Stick(Rx) : zrz ? Stick(Z) : null, rxry ? Stick(Ry) : zrz ? Stick(Rz) : null,
            Trigger(Simulation, Brake) ?? (rxry && zrz ? Trigger(Desktop, Z) : null), Trigger(Simulation, Accelerator) ?? (rxry && zrz ? Trigger(Desktop, Rz) : null), dx, dy, set) { TimeUs = nowUs });
    }

    /// <summary>Enough of a pad to be listed: the X and Y axes and at least one button (keyboards and mice sometimes declare an empty joystick).</summary>
    public static bool LooksLikePad(IReadOnlyList<HidField> layout) => layout.Any(f => f is { Page: Desktop, Usage: X }) && layout.Any(f => f is { Page: Desktop, Usage: Y }) && layout.Any(f => f.Page == ButtonPage);
}

/// <summary>Where one control sits in the input report: bit offset (the report id is byte 0), size and logical range. Page 9 is the buttons.</summary>
public sealed record HidField(int Page, int Usage, int ReportId, int Bit, int Bits, int Min, int Max)
{
    public int Read(ReadOnlySpan<byte> d)
    {
        long v = 0;
        for (int i = 0; i < Bits; i++) if ((d[(Bit + i) / 8] >> ((Bit + i) % 8) & 1) != 0) v |= 1L << i;
        return (int)(Min < 0 && Bits < 32 && (v >> (Bits - 1) & 1) != 0 ? v - (1L << Bits) : v); // a negative minimum means a signed field
    }
}

/// <summary>Output reports for vibration and light (PlayStation pads). Bluetooth reports carry a CRC in the last four bytes.</summary>
public static class PadOutput
{
    /// <param name="motors">Strong (left) and weak (right) motor; null leaves them alone.</param>
    /// <param name="color">Light bar colour; null leaves it alone.</param>
    public static byte[] DualShock4(bool bluetooth, (byte Strong, byte Weak)? motors, (byte R, byte G, byte B)? color)
    {
        var o = new byte[bluetooth ? 78 : 32]; int at = bluetooth ? 3 : 1;
        o[0] = (byte)(bluetooth ? 0x11 : 0x05);
        if (bluetooth) o[1] = 0xC4; // HID data + CRC, and the pad's usual 4 ms report interval
        if (motors is { } m) { o[at] |= 0x01; o[at + 3] = m.Weak; o[at + 4] = m.Strong; }
        if (color is { } c) { o[at] |= 0x02; o[at + 5] = c.R; o[at + 6] = c.G; o[at + 7] = c.B; }
        return bluetooth ? Sign(o) : o;
    }

    /// <param name="sequence">Bluetooth only: a counter (0..15) that changes at each report.</param>
    /// <param name="releaseLight">Ends the pad's own light animation, needed once before the light bar obeys.</param>
    public static byte[] DualSense(bool bluetooth, (byte Strong, byte Weak)? motors, (byte R, byte G, byte B)? color, int sequence = 0, bool releaseLight = false)
    {
        var o = new byte[bluetooth ? 78 : 63]; int at = bluetooth ? 3 : 1;
        o[0] = (byte)(bluetooth ? 0x31 : 0x02);
        if (bluetooth) { o[1] = (byte)((sequence & 0x0F) << 4); o[2] = 0x10; }
        if (motors is { } m) { o[at] |= 0x03; o[at + 2] = m.Weak; o[at + 3] = m.Strong; }
        if (color is { } c) { o[at + 1] |= 0x04; o[at + 44] = c.R; o[at + 45] = c.G; o[at + 46] = c.B; }
        if (releaseLight) { o[at + 38] |= 0x02; o[at + 41] = 0x02; }
        return bluetooth ? Sign(o) : o;
    }

    private static byte[] Sign(byte[] o) { BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(^4..), PadParsers.Crc(0xA2, o.AsSpan(..^4))); return o; }
}
