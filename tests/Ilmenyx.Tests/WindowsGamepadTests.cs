// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Ilmenyx.TestSupport;
using Xunit;
using static Ilmenyx.Core.GamepadButtons;

namespace Ilmenyx.Tests;

/// <summary>Windows pads: raw bytes written by hand (positions from the Linux drivers' structs), then the readers over simulated devices. Nothing here opens a real device, so it also runs on Linux.</summary>
public class WindowsGamepadTests
{
    // ---- fixtures: a pad at rest, one byte changed at a time ----

    private static byte[] Rest(string pad)
    {
        byte[] r;
        switch (pad)
        {
            case "ds4": r = new byte[64]; r[0] = 0x01; Common(1); r[30] = 0x07; r[33] = 1; r[35] = r[39] = 0x80; return r;
            case "ds4bt": r = new byte[78]; r[0] = 0x11; r[1] = 0xC0; Common(3); r[32] = 0x07; r[35] = 1; r[37] = r[41] = 0x80; return Signed(r);
            case "ds4short": r = new byte[10]; r[0] = 0x01; Common(1); return r;
            case "ds": r = new byte[64]; r[0] = 0x01; Sticks(1); r[8] = 0x08; r[33] = r[37] = 0x80; r[53] = 0x07; return r;
            case "dsbt": r = new byte[78]; r[0] = 0x31; Sticks(2); r[9] = 0x08; r[34] = r[38] = 0x80; r[54] = 0x07; return Signed(r);
            case "dsshort": r = new byte[78]; r[0] = 0x01; Common(1); return r;
            default: throw new ArgumentException(pad);
        }
        void Sticks(int at) { for (int i = 0; i < 4; i++) r[at + i] = 0x80; }
        void Common(int at) { Sticks(at); r[at + 4] = 0x08; }
    }
    private static byte[] Signed(byte[] r) { BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(74), PadParsers.Crc(0xA1, r.AsSpan(0, 74))); return r; }
    private static PadReport? Parse(string pad, byte[] r) => pad switch
    {
        "ds4" => PadParsers.DualShock4(r, false, 7), "ds4bt" => PadParsers.DualShock4(Signed(r), true, 7), "ds4short" => PadParsers.DualShock4(r, true, 7),
        "ds" => PadParsers.DualSense(r, false, 7), "dsbt" => PadParsers.DualSense(Signed(r), true, 7), _ => PadParsers.DualSense(r, true, 7),
    };
    private static PadReport With(string pad, params (int At, int Value)[] bytes) { var r = Rest(pad); foreach (var (at, v) in bytes) r[at] = (byte)v; return Parse(pad, r)!; }

    // Buttons byte and sticks/triggers offsets of each report, from the structs in hid-playstation.c.
    public static TheoryData<string, int, int, int> PlayStation => new() { { "ds4", 1, 5, 8 }, { "ds4bt", 3, 7, 10 }, { "ds4short", 1, 5, 8 }, { "ds", 1, 8, 5 }, { "dsbt", 2, 9, 6 }, { "dsshort", 1, 5, 8 } };

    [Theory] [MemberData(nameof(PlayStation))]
    public void PlayStationReports(string pad, int sticks, int buttons, int triggers)
    {
        var rest = With(pad).State;
        Assert.Empty(rest.Buttons); Assert.Equal((0d, 0d, 0d, 0d, 0d, 0d), (rest.LeftX, rest.LeftY, rest.RightX, rest.RightY, rest.LeftTrigger, rest.RightTrigger)); Assert.Equal((0, 0), (rest.DPadX, rest.DPadY)); Assert.Equal(7, rest.TimeUs);
        foreach (var (at, bit, name) in new[] { (0, 4, West), (0, 5, South), (0, 6, East), (0, 7, North), (1, 0, L1), (1, 1, R1), (1, 2, L2), (1, 3, R2), (1, 4, Select), (1, 5, Start), (1, 6, L3), (1, 7, R3), (2, 0, Guide) })
            Assert.Equal([name], With(pad, (buttons + at, (at == 0 ? 8 : 0) | 1 << bit)).State.Buttons);
        var hat = new[] { (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, 0) };
        for (int i = 0; i < hat.Length; i++) { var s = With(pad, (buttons, i)).State; Assert.Equal(hat[i], (s.DPadX!.Value, s.DPadY!.Value)); }
        Assert.Equal([DPadUp, DPadRight], With(pad, (buttons, 1)).State.Buttons.Order().Reverse());
        Func<GamepadState, double?>[] axes = [s => s.LeftX, s => s.LeftY, s => s.RightX, s => s.RightY];
        for (int i = 0; i < 4; i++) { Assert.Equal(-1, axes[i](With(pad, (sticks + i, 0)).State)); Assert.Equal(1, axes[i](With(pad, (sticks + i, 255)).State)); Assert.Equal(0, axes[i](With(pad, (sticks + i, 127)).State)); }
        Assert.Equal(1, With(pad, (triggers, 255)).State.LeftTrigger); Assert.Equal(1, With(pad, (triggers + 1, 255)).State.RightTrigger); Assert.Equal(51 / 255.0, With(pad, (triggers, 51)).State.LeftTrigger);
    }

    [Theory] [InlineData("ds4", 34, 942, 7)] [InlineData("ds4bt", 36, 942, 9)] [InlineData("ds", 32, 1080, 10)] [InlineData("dsbt", 33, 1080, 11)]
    public void Touchpad(string pad, int before, int height, int click)
    {
        int p = before + 1;
        Assert.Empty(With(pad).Touch!.Touches);
        int x = 1919, y = height - 1;
        var one = With(pad, (p, 0x05), (p + 1, x & 255), (p + 2, x >> 8 | (y & 15) << 4), (p + 3, y >> 4), (click, 2)).Touch!;
        Assert.Equal([(1d, 1d)], one.Touches); Assert.True(one.Click);
        Assert.Equal([(0d, 0d), (0d, 0d)], With(pad, (p, 0), (p + 4, 1)).Touch!.Touches);
    }

    [Fact]
    public void DualShock4UsesTheNewestOfSeveralTouchFrames()
    {
        var t = With("ds4bt", (35, 2), (37, 0x01), (46, 0x01), (47, 0x7F), (48, 0x07), (50, 0x80)).Touch!; // frame 2 at 36 + 9: finger at the right edge
        Assert.Equal((1d, 0d), Assert.Single(t.Touches));
    }

    [Theory] [InlineData("ds4", 13)] [InlineData("ds4bt", 15)] [InlineData("ds", 16)] [InlineData("dsbt", 17)]
    public void MotionIsInDegreesPerSecondAndG(string pad, int gyro)
    {
        var m = With(pad, (gyro, 0x40), (gyro + 1, 0x06), (gyro + 2, 0xF0), (gyro + 3, 0xFF), (gyro + 8, 0x00), (gyro + 9, 0x20)).Motion!.Value; // gyro x 1600, y -16, accel y 8192
        Assert.Equal((100d, -1d, 0d), (m.Gx, m.Gy, m.Gz)); Assert.Equal((0d, 1d, 0d), (m.Ax, m.Ay, m.Az)); Assert.Equal(7, m.TimeUs);
    }

    [Theory]
    [InlineData("ds4", 0x03, 35, "Discharging")] [InlineData("ds4", 0x0A, 100, "Discharging")] [InlineData("ds4", 0x15, 55, "Charging")] [InlineData("ds4", 0x1B, 100, "Full")]
    [InlineData("ds4bt", 0x00, 5, "Discharging")] [InlineData("ds", 0x01, 15, "Discharging")] [InlineData("ds", 0x19, 95, "Charging")] [InlineData("dsbt", 0x2A, 100, "Full")]
    public void PlayStationBattery(string pad, int value, int percent, string status) =>
        Assert.Equal(new GamepadBattery(percent, status), With(pad, (pad switch { "ds4" => 30, "ds4bt" => 32, "ds" => 53, _ => 54 }, value)).Battery);

    [Fact]
    public void BatteryIsNotInventedWhenThePadReportsAFault()
    {
        Assert.Null(With("ds4", (30, 0x1E)).Battery); Assert.Null(With("ds", (53, 0xF0)).Battery); Assert.Null(With("ds", (53, 0xA0)).Battery!.Percent);
        Assert.Null(With("ds4short").Battery); Assert.Null(With("ds4short").Touch); Assert.Null(With("ds4short").Motion);
        Assert.Null(PadParsers.XInputBattery(1, 3)); Assert.Null(PadParsers.XInputBattery(255, 0)); Assert.Null(PadParsers.XInputBattery(0, 0));
        Assert.Equal([5, 15, 50, 100], Enumerable.Range(0, 4).Select(l => PadParsers.XInputBattery(2, l)!.Percent!.Value));
        Assert.Equal("~15", PadParsers.XInputBattery(3, 1)!.PercentText); Assert.Equal("15", new GamepadBattery(15, null).PercentText);
    }

    [Fact]
    public void ShortDamagedOrUnknownReportsAreIgnored()
    {
        foreach (string pad in new[] { "ds4", "ds4bt", "ds", "dsbt" })
        {
            bool bt = pad.EndsWith("bt"); var full = Rest(pad);
            for (int n = 0; n < full.Length; n++) { var cut = full[..n]; Assert.Null(pad.StartsWith("ds4") ? PadParsers.DualShock4(cut, bt, 0) : PadParsers.DualSense(cut, bt, 0)); }
            full[0] = 0x77; Assert.Null(pad.StartsWith("ds4") ? PadParsers.DualShock4(full, bt, 0) : PadParsers.DualSense(full, bt, 0));
        }
        var damaged = Rest("ds4bt"); damaged[3] ^= 1; Assert.Null(PadParsers.DualShock4(damaged, true, 0)); // CRC no longer matches
        damaged = Rest("dsbt"); damaged[20] ^= 1; Assert.Null(PadParsers.DualSense(damaged, true, 0));
        var touches = Rest("ds4"); touches[33] = 4; Assert.Null(PadParsers.DualShock4(touches, false, 0));
        var dongle = Rest("ds4"); dongle[31] = 4; Assert.Null(PadParsers.DualShock4(dongle, false, 0, dongle: true)); Assert.NotNull(PadParsers.DualShock4(dongle, false, 0)); // adapter with no pad
        for (int n = 0; n < 12; n++) { Assert.Null(PadParsers.SwitchPro(SwitchRest()[..n], 0)); Assert.Null(PadParsers.SwitchPro(new byte[] { 0x3F, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0 }[..n], 0)); }
        Assert.Null(PadParsers.SwitchPro(new byte[64], 0));
        for (int n = 0; n < 16; n++) Assert.Null(PadParsers.XInput(new byte[n], 0));
        for (int n = 0; n < 8; n++) Assert.Null(PadParsers.Generic(SimGeneric.Fields, new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }[..n], 0));
        Assert.Null(PadParsers.Generic(SimGeneric.Fields, [2, 0, 0, 0, 0, 0, 0, 0], 0)); // another report of the same device
    }

    // ---- XInput ----

    [Fact]
    public void XInputState()
    {
        static GamepadState P(int buttons = 0, byte lt = 0, byte rt = 0, short lx = 0, short ly = 0, short rx = 0, short ry = 0)
        {
            var b = new byte[16]; b[0] = 9; BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)buttons); b[6] = lt; b[7] = rt;
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(8), lx); BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(10), ly); BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(12), rx); BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(14), ry);
            return PadParsers.XInput(b, 3)!;
        }
        foreach (var (bit, name) in new[] { (0x1, DPadUp), (0x2, DPadDown), (0x4, DPadLeft), (0x8, DPadRight), (0x10, Start), (0x20, Select), (0x40, L3), (0x80, R3), (0x100, L1), (0x200, R1), (0x400, Guide), (0x1000, South), (0x2000, East), (0x4000, West), (0x8000, North) })
            Assert.Equal([name], P(bit).Buttons);
        Assert.Equal((1, -1), (P(0x9).DPadX!.Value, P(0x9).DPadY!.Value)); Assert.Equal((-1, 1), (P(0x6).DPadX!.Value, P(0x6).DPadY!.Value));
        var up = P(lx: short.MaxValue, ly: short.MaxValue, rx: short.MinValue, ry: short.MinValue); // XInput: up is positive
        Assert.Equal((1d, -1d, -1d, 1d), (up.LeftX, up.LeftY, up.RightX, up.RightY));
        Assert.Equal((0d, 0d), (P(lx: 100).LeftX, P(ly: -100).LeftY)); Assert.Equal((1d, 0d), (P(lt: 255).LeftTrigger, P(lt: 255).RightTrigger)); Assert.Equal(1d, P(rt: 255).RightTrigger); Assert.Equal(3, P().TimeUs);
    }

    // ---- Switch Pro ----

    private static byte[] SwitchRest() { var r = new byte[64]; r[0] = 0x30; r[2] = 0x81; r[6] = r[9] = 0xD0; r[7] = r[10] = 0x07; r[8] = r[11] = 0x7D; return r; } // both axes 2000 = 0x7D0

    [Fact]
    public void SwitchProFullReport()
    {
        PadReport P(params (int At, int Value)[] b) { var r = SwitchRest(); foreach (var (at, v) in b) r[at] = (byte)v; return PadParsers.SwitchPro(r, 5)!; }
        var rest = P(); Assert.Empty(rest.State.Buttons); Assert.Equal((0d, 0d, 0d, 0d), (rest.State.LeftX, rest.State.LeftY, rest.State.RightX, rest.State.RightY)); Assert.Null(rest.State.LeftTrigger);
        foreach (var (at, bit, name) in new[] { (3, 0, West), (3, 1, North), (3, 2, South), (3, 3, East), (3, 6, R1), (3, 7, R2), (4, 0, Select), (4, 1, Start), (4, 2, R3), (4, 3, L3), (4, 4, Guide), (5, 0, DPadDown), (5, 1, DPadUp), (5, 2, DPadRight), (5, 3, DPadLeft), (5, 6, L1), (5, 7, L2) })
            Assert.Equal([name], P((at, 1 << bit)).State.Buttons);
        Assert.Equal((-1, -1), (P((5, 0x0A)).State.DPadX!.Value, P((5, 0x0A)).State.DPadY!.Value));
        var max = P((6, 0xAC), (7, 0xCD), (8, 0xDA)).State; Assert.Equal((1d, -1d), (max.LeftX, max.LeftY)); // 0xDAC = 3500: right and up
        var min = P((9, 0xF4), (10, 0x41), (11, 0x1F)).State; Assert.Equal((-1d, 1d), (min.RightX, min.RightY)); // 0x1F4 = 500
        Assert.Equal((100, "Discharging"), (rest.Battery!.Percent, rest.Battery.Status)); Assert.True(rest.Battery.Approximate);
        Assert.Equal((15, "Charging"), (P((2, 0x31)).Battery!.Percent, P((2, 0x31)).Battery!.Status)); Assert.Null(P((2, 0xE0)).Battery);
    }

    [Fact]
    public void SwitchProSimpleReport()
    {
        GamepadState P(int b1 = 0, int b2 = 0, int hat = 8, ushort lx = 0x8000, ushort ly = 0x8000) { var r = new byte[12]; r[0] = 0x3F; r[1] = (byte)b1; r[2] = (byte)b2; r[3] = (byte)hat; BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), lx); BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), ly); r[9] = r[11] = 0x80; return PadParsers.SwitchPro(r, 0)!.State; }
        string[] one = [South, East, West, North, L1, R1, L2, R2], two = [Select, Start, L3, R3, Guide];
        for (int i = 0; i < 8; i++) Assert.Equal([one[i]], P(1 << i).Buttons);
        for (int i = 0; i < 5; i++) Assert.Equal([two[i]], P(b2: 1 << i).Buttons);
        Assert.Equal([DPadLeft], P(hat: 6).Buttons); Assert.Equal(0d, P().LeftX); Assert.Equal((1d, -1d), (P(lx: 65535, ly: 0).LeftX, P(lx: 65535, ly: 0).LeftY));
    }

    // ---- generic HID ----

    [Fact]
    public void GenericPadOrderHatAndMissingAxes()
    {
        static GamepadState P(params byte[] r) => PadParsers.Generic(SimGeneric.Fields, r, 4)!.State;
        string[] order = [West, South, East, North, L1, R1, L2, R2, Select, Start, L3, R3, Guide];
        for (int i = 0; i < order.Length; i++) { int v = 0x0F | 1 << (4 + i); Assert.Equal([order[i]], P(1, 128, 128, 128, 128, (byte)v, (byte)(v >> 8), (byte)(v >> 16)).Buttons); }
        var s = P(1, 0, 255, 255, 0, 0x03, 0, 0);
        Assert.Equal((-1d, 1d, 1d, -1d), (s.LeftX, s.LeftY, s.RightX, s.RightY)); Assert.Equal((1, 1), (s.DPadX!.Value, s.DPadY!.Value)); Assert.Null(s.LeftTrigger); Assert.Null(s.RightTrigger);

        HidField[] two = [new(1, 0x30, 0, 8, 8, 0, 255), new(1, 0x31, 0, 16, 8, 0, 255), new(9, 1, 0, 24, 1, 0, 1)]; // arcade stick: two axes, no hat
        var t = PadParsers.Generic(two, [0, 128, 128, 1], 0)!.State;
        Assert.Equal([West], t.Buttons); Assert.Null(t.RightX); Assert.Null(t.RightY); Assert.Null(t.DPadX); Assert.True(PadParsers.LooksLikePad(two)); Assert.False(PadParsers.LooksLikePad(two[..2])); Assert.False(PadParsers.LooksLikePad(two[1..]));
    }

    [Fact]
    public void GenericPadWithSixAxesSignedFieldsAndFourWayHat()
    {
        HidField A(int usage, int i) => new(1, usage, 0, 8 + i * 12, 12, -2048, 2047);
        HidField[] six = [A(0x30, 0), A(0x31, 1), A(0x32, 2), A(0x33, 3), A(0x34, 4), A(0x35, 5), new(1, 0x39, 0, 80, 4, 1, 4)];
        static byte[] Pack(int hat, params int[] v) { var r = new byte[11]; for (int i = 0; i < v.Length; i++) for (int b = 0; b < 12; b++) if ((v[i] >> b & 1) != 0) r[(8 + i * 12 + b) / 8] |= (byte)(1 << ((8 + i * 12 + b) % 8)); r[10] = (byte)hat; return r; }
        var s = PadParsers.Generic(six, Pack(2, -2048, 2047, -2048, 2047, -2048, 2047), 0)!.State;
        Assert.Equal((-1d, 1d, 1d, -1d), (s.LeftX, s.LeftY, s.RightX, s.RightY)); Assert.Equal((0d, 1d), (s.LeftTrigger, s.RightTrigger)); Assert.Equal((1, 0), (s.DPadX!.Value, s.DPadY!.Value));
        Assert.Equal((0, 0), (PadParsers.Generic(six, Pack(0, 0), 0)!.State.DPadX!.Value, PadParsers.Generic(six, Pack(0, 0), 0)!.State.DPadY!.Value));
        HidField[] pedals = [new(1, 0x30, 0, 8, 8, 0, 255), new(1, 0x31, 0, 16, 8, 0, 255), new(2, 0xC5, 0, 24, 8, 0, 255), new(2, 0xC4, 0, 32, 8, 0, 255)]; // simulation page: brake left, accelerator right
        var p = PadParsers.Generic(pedals, [0, 128, 128, 255, 0], 0)!.State; Assert.Equal((1d, 0d), (p.LeftTrigger, p.RightTrigger));
    }

    // ---- output reports ----

    [Fact]
    public void CrcIsTheCommonOne() => Assert.Equal(0xCBF43926u, PadParsers.Crc((byte)'1', "23456789"u8)); // the published check value of CRC-32

    [Fact]
    public void DualShock4Output()
    {
        var usb = PadOutput.DualShock4(false, (0xA0, 0x50), (1, 2, 3));
        Assert.Equal(32, usb.Length); Assert.Equal(new byte[] { 0x05, 0x03, 0, 0, 0x50, 0xA0, 1, 2, 3, 0 }, usb[..10]);
        var bt = PadOutput.DualShock4(true, (0xA0, 0x50), null);
        Assert.Equal(78, bt.Length); Assert.Equal(new byte[] { 0x11, 0xC4, 0, 0x01, 0, 0, 0x50, 0xA0, 0, 0, 0 }, bt[..11]);
        Assert.Equal(PadParsers.Crc(0xA2, bt.AsSpan(0, 74)), BinaryPrimitives.ReadUInt32LittleEndian(bt.AsSpan(74)));
        Assert.Equal(0x02, PadOutput.DualShock4(false, null, (9, 9, 9))[1]);
    }

    [Fact]
    public void DualSenseOutput()
    {
        var usb = PadOutput.DualSense(false, (0xA0, 0x50), (1, 2, 3));
        Assert.Equal(63, usb.Length); Assert.Equal(new byte[] { 0x02, 0x03, 0x04, 0x50, 0xA0 }, usb[..5]); Assert.Equal(new byte[] { 1, 2, 3 }, usb[45..48]);
        var bt = PadOutput.DualSense(true, null, (1, 2, 3), sequence: 18, releaseLight: true);
        Assert.Equal(78, bt.Length); Assert.Equal(new byte[] { 0x31, 0x20, 0x10, 0x00, 0x04 }, bt[..5]); Assert.Equal(new byte[] { 1, 2, 3 }, bt[47..50]); Assert.Equal((0x02, 0x02), (bt[41], bt[44]));
        Assert.Equal(PadParsers.Crc(0xA2, bt.AsSpan(0, 74)), BinaryPrimitives.ReadUInt32LittleEndian(bt.AsSpan(74)));
    }

    // ---- readers over simulated devices ----

    private static async Task Until(Func<bool> ok, string what, int ms = 5000) { long end = Environment.TickCount64 + ms; while (!ok()) { Assert.True(Environment.TickCount64 < end, "timed out: " + what); await Task.Delay(5); } }

    public static TheoryData<string> Keys => [.. SimPad.AllKeys, "ps5bt", "switchbt"];

    [Theory] [MemberData(nameof(Keys))]
    public async Task ReadsStopWhenCancelledAndWhenUnplugged(string key)
    {
        var sim = SimPad.Create(key); var pads = new WindowsGamepads(new FakePadSource(sim)); var g = Assert.Single(pads.Enumerate());
        GamepadState? last = null; using var cts = new CancellationTokenSource();
        var read = pads.RunAsync(g, s => last = s, cts.Token);
        await Until(() => last is not null, "first state"); Assert.Empty(last!.Buttons); Assert.Equal(0, last.LeftX);
        sim.Pose = new(Lx: 1, Ly: -1, Buttons: [South]); await Until(() => last!.Buttons.Contains(South), "South"); Assert.Equal((1d, -1d), (last!.LeftX, last.LeftY)); Assert.True(last.TimeUs > 0);
        cts.Cancel(); await read.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(0, sim.Open);

        read = pads.RunAsync(g, s => last = s, CancellationToken.None); await Task.Delay(100); Assert.False(read.IsCompleted);
        sim.Connected = false; await read.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Empty(pads.Enumerate()); Assert.Equal(0, sim.Open);
        await pads.RunAsync(g, _ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); // gone: ends, does not throw
        sim.Connected = true; Assert.Equal(g.Id, Assert.Single(pads.Enumerate()).Id);
    }

    [Fact]
    public void ListingHidesTheXInputTwinAndTheSerial()
    {
        var pads = new WindowsGamepads(new FakePadSource(SimPad.AllKeys.Select(SimPad.Create).ToArray()));
        var list = pads.Enumerate();
        Assert.Equal(6, list.Count); Assert.Equal(6, list.Select(g => g.Id).Distinct().Count()); Assert.All(list, g => Assert.DoesNotContain("a1b2c3d4e5f6", g.Id));
        var x = Assert.Single(list, g => g.Family == GamepadFamily.Xbox); Assert.Equal((0x045e, 0x028e, GamepadBus.Usb, "xinput:0"), (x.Vid, x.Pid, x.Bus, x.EventPath)); Assert.Equal(ArtModel.Xbox360, GamepadView.ArtFor(x));
        Assert.Equal(3, list.Count(g => g.TouchpadPath is not null && g.MotionPath is not null)); Assert.Single(list, g => g.Bus == GamepadBus.Bluetooth);
        Assert.Equal(GamepadFamily.Generic, list.Single(g => g.Vid == 0x0079).Family);
    }

    private sealed class SameSerial(params HidPad[] hid) : IPadSource
    {
        public IReadOnlyList<HidPad> ListHid() => hid;
        public IPadDevice Open(string path) => throw new IOException("in use");
        public bool XInputState(int slot, Span<byte> state) => slot == 1;
        public (int Vid, int Pid)? XInputIds(int slot) => null;
        public (int Type, int Level)? XInputBattery(int slot) => null;
        public bool XInputVibrate(int slot, ushort strong, ushort weak) => false;
    }

    [Fact]
    public async Task EqualSerialsGetTheirOwnIdsAndABusyPadSaysWhy()
    {
        var pads = new WindowsGamepads(new SameSerial(new("a", 0x79, 6, "", "0000", 8, SimGeneric.Fields), new("b", 0x79, 6, "", "0000", 8, SimGeneric.Fields), new("c", 0x054c, 0x05c4, "", "", 64, [])));
        var list = pads.Enumerate(); Assert.Equal(4, list.Select(g => g.Id).Distinct().Count()); Assert.All(list, g => Assert.NotEmpty(g.Name));
        Assert.Equal((0x045e, 0x028e, GamepadBus.Other), (list[0].Vid, list[0].Pid, list[0].Bus)); // no ids known: the default Xbox 360 ones
        await Assert.ThrowsAsync<IOException>(() => pads.RunAsync(list[1], _ => { }, CancellationToken.None)); Assert.Null(pads.ReadBattery(list[3]));
        Assert.False(await pads.RumbleAsync(list[3], 1, 1, 10, CancellationToken.None)); Assert.False(pads.SetLight(list[3], 1, 1, 1));
    }

    [Fact]
    public async Task BatteryLightAndVibration()
    {
        var ps4 = SimPad.Create("ps4bt"); var ps5 = SimPad.Create("ps5"); var xbox = (SimXbox)SimPad.Create("xbox"); var sw = SimPad.Create("switch"); var generic = SimPad.Create("generic");
        var pads = new WindowsGamepads(new FakePadSource(ps4, ps5, xbox, sw, generic));
        var by = pads.Enumerate().ToDictionary(g => (g.Vid, g.Pid)); GamepadInfo G(int v, int p) => by[(v, p)];
        ps4.Pose = new(Battery: 32); xbox.Pose = new(Battery: 20);
        Assert.Equal(new GamepadBattery(35, "Discharging"), pads.ReadBattery(G(0x054c, 0x09cc))); Assert.Equal(15, pads.ReadBattery(G(0x045e, 0x028e))!.Percent); Assert.Equal(75, pads.ReadBattery(G(0x057e, 0x2009))!.Percent); Assert.Null(pads.ReadBattery(G(0x0079, 0x0006)));

        var ds4 = G(0x054c, 0x09cc); Assert.Equal((false, true), (pads.ReadLight(ds4)!.Known, pads.ReadLight(ds4)!.CanWrite)); Assert.Null(pads.ReadLight(G(0x057e, 0x2009)));
        Assert.True(pads.SetLight(ds4, 300, 0, 7)); Assert.Equal(new GamepadLight(255, 0, 7, true), pads.ReadLight(ds4)); Assert.Equal((0x11, 255, 7), (ps4.Written[^1][0], ps4.Written[^1][8], ps4.Written[^1][10]));
        Assert.True(pads.SetLight(G(0x054c, 0x0ce6), 0, 9, 0)); Assert.Equal(2, ps5.Written.Count); Assert.Equal(9, ps5.Written[1][46]);

        ps4.Written.Clear(); Assert.True(await pads.RumbleAsync(ds4, 0xA000, 0x5000, 20, CancellationToken.None));
        Assert.Equal([(0xA0, 0x50), (0, 0)], ps4.Written.Select(w => ((int)w[7], (int)w[6])));
        ps4.Written.Clear(); using (var stop = new CancellationTokenSource(50)) await pads.RumbleAsync(ds4, 0xA000, 0, 60_000, stop.Token); Assert.Equal(0, ps4.Written[^1][7]); // cancelled: still switched off
        Assert.True(await pads.RumbleAsync(G(0x045e, 0x028e), 1, 2, 5, CancellationToken.None)); Assert.Equal(((ushort)0, (ushort)0), xbox.Motors); Assert.Equal(2, xbox.Vibrations);
        Assert.False(await pads.RumbleAsync(G(0x057e, 0x2009), 1, 1, 5, CancellationToken.None)); Assert.False(await pads.RumbleAsync(G(0x0079, 0x0006), 1, 1, 5, CancellationToken.None));
        Assert.Equal(0, ps4.Open + ps5.Open + sw.Open);
    }

    [Fact]
    public async Task TouchAndMotionComeFromTheSameReports()
    {
        var sim = SimPad.Create("ps4bt"); var pads = new WindowsGamepads(new FakePadSource(sim)); var g = Assert.Single(pads.Enumerate());
        sim.Pose = new(Finger: (0.5, 1), PadClick: true); TouchpadState? touch = null; MotionSample? motion = null; using var cts = new CancellationTokenSource();
        var a = pads.RunTouchpadAsync(g.TouchpadPath!, t => touch = t, cts.Token); var b = pads.RunMotionAsync(g.MotionPath!, m => motion = m, cts.Token);
        await Until(() => touch is not null && motion is not null, "touch and motion"); cts.Cancel(); await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(touch!.Click); Assert.Equal(0.5, Assert.Single(touch.Touches).X, 2); Assert.Equal(1, motion!.Value.Ay);
    }
}
