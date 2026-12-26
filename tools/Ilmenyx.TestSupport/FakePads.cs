// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Source shared (linked) by the unit tests and tools/Ilmenyx.PadSim: simulated pads that produce the raw bytes a real one sends. No real device is opened.
using System.Buffers.Binary;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.TestSupport;

/// <summary>What the simulated hand does. Sticks -1..1 with positive = right/down; battery 0..100.</summary>
internal sealed record PadPose(double Lx = 0, double Ly = 0, double Rx = 0, double Ry = 0, double Lt = 0, double Rt = 0, int Battery = 75, (double X, double Y)? Finger = null, bool PadClick = false, params string[] Buttons)
{
    public bool Has(string b) => Buttons.Contains(b);
}

internal abstract class SimPad(string key, HidPad? hid)
{
    private PadPose pose = new(); private int version;
    public string Key => key;
    public HidPad? Hid => hid;
    public PadPose Pose { get => pose; set { pose = value; Interlocked.Increment(ref version); } }
    public int Version => Volatile.Read(ref version);
    public bool Connected { get; set; } = true;
    public List<byte[]> Written { get; } = [];
    public int Open;
    /// <summary>Simple pads report only when something changes; the others all the time.</summary>
    public virtual bool OnlyChanges => false;
    public bool AnalogTriggers { get; init; } = true;
    public bool HasTouch { get; init; }
    public bool HasBattery { get; init; } = true;
    public abstract byte[] Report();
    public virtual void OnWrite(byte[] report) { lock (Written) Written.Add(report); }
    public virtual void OnFeature(byte id) { }

    protected static byte U8(double v) => (byte)Math.Clamp(Math.Round(v * 127.5 + 127.5), 0, 255);
    protected int Hat(int centre) => (Pose.Has("DPadUp"), Pose.Has("DPadRight"), Pose.Has("DPadDown"), Pose.Has("DPadLeft")) switch
    {
        (true, false, _, false) => 0, (true, true, _, _) => 1, (false, true, false, _) => 2, (_, true, true, _) => 3, (_, false, true, false) => 4, (_, _, true, true) => 5, (false, _, false, true) => 6, (true, _, _, true) => 7, _ => centre,
    };
    protected int Bits(params string[] names) { int v = 0; for (int i = 0; i < names.Length; i++) if (Pose.Has(names[i])) v |= 1 << i; return v; }

    public static readonly string[] AllKeys = ["ps4", "ps4bt", "ps5", "xbox", "switch", "generic"];
    public static SimPad Create(string key) => key switch
    {
        "ps4" => new SimDualShock4(false), "ps4bt" => new SimDualShock4(true), "ps5" => new SimDualSense(false), "ps5bt" => new SimDualSense(true), "xbox" => new SimXbox(), "switch" => new SimSwitchPro(false), "switchbt" => new SimSwitchPro(true), "generic" => new SimGeneric(),
        _ => throw new ArgumentException($"Unknown pad '{key}'. Use: {string.Join(", ", AllKeys)}, ps5bt, switchbt."),
    };
    protected static HidPad Device(string key, int vid, int pid, string name, bool bluetooth, int input, string serial = "", IReadOnlyList<HidField>? layout = null) =>
        new(bluetooth ? $@"\\?\hid#{{00001124-0000-1000-8000-00805f9b34fb}}_vid&0002{vid:x4}_pid&{pid:x4}#sim-{key}" : $@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}#sim-{key}", vid, pid, name, serial, input, layout ?? []);
    protected static void Sign(byte[] r) => BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(^4..), PadParsers.Crc(0xA1, r.AsSpan(..^4)));

    protected void PlayStationButtons(Span<byte> b, int centre = 8)
    {
        b[0] = (byte)(Hat(centre) | Bits("West", "South", "East", "North") << 4);
        b[1] = (byte)(Bits("L1", "R1", "L2", "R2", "Select", "Start", "L3", "R3") | (Pose.Lt > 0 ? 4 : 0) | (Pose.Rt > 0 ? 8 : 0));
        b[2] = (byte)(Bits("Guide") | (Pose.PadClick ? 2 : 0));
    }
    protected void Touch(Span<byte> p, int width, int height)
    {
        p[0] = p[4] = 0x80;
        if (Pose.Finger is not { } f) return;
        int x = (int)Math.Round(f.X * (width - 1)), y = (int)Math.Round(f.Y * (height - 1));
        p[0] = 1; p[1] = (byte)x; p[2] = (byte)(x >> 8 | (y & 0x0F) << 4); p[3] = (byte)(y >> 4);
    }
    protected static void Still(Span<byte> motion) => BinaryPrimitives.WriteInt16LittleEndian(motion[8..], 8192); // no rotation, 1 g up (accelerometer Y)
}

internal sealed class SimDualShock4 : SimPad
{
    private readonly bool bluetooth; private bool full;
    public SimDualShock4(bool bluetooth) : base(bluetooth ? "ps4bt" : "ps4", Device(bluetooth ? "ps4bt" : "ps4", 0x054c, 0x09cc, "Wireless Controller", bluetooth, bluetooth ? 547 : 64, bluetooth ? "a1b2c3d4e5f6" : "")) { this.bluetooth = bluetooth; HasTouch = true; }
    public override void OnFeature(byte id) { if (id == 0x02) full = true; }
    public override byte[] Report()
    {
        var r = new byte[!bluetooth ? 64 : 78];
        r[0] = (byte)(bluetooth && full ? 0x11 : 0x01);
        var c = r.AsSpan(bluetooth && full ? 3 : 1);
        c[0] = U8(Pose.Lx); c[1] = U8(Pose.Ly); c[2] = U8(Pose.Rx); c[3] = U8(Pose.Ry); PlayStationButtons(c[4..]); c[7] = (byte)Math.Round(Pose.Lt * 255); c[8] = (byte)Math.Round(Pose.Rt * 255);
        if (bluetooth && !full) return [.. r, .. new byte[469]]; // Windows pads the short report to the longest one
        Still(c[12..]); c[29] = (byte)Math.Min(10, Pose.Battery / 10); c[32] = 1; Touch(c[34..], 1920, 942);
        if (bluetooth) Sign(r);
        return r;
    }
}

internal sealed class SimDualSense : SimPad
{
    private readonly bool bluetooth; private bool full;
    public SimDualSense(bool bluetooth) : base(bluetooth ? "ps5bt" : "ps5", Device(bluetooth ? "ps5bt" : "ps5", 0x054c, 0x0ce6, "DualSense Wireless Controller", bluetooth, bluetooth ? 78 : 64, bluetooth ? "a1b2c3d4e5f7" : "")) { this.bluetooth = bluetooth; HasTouch = true; }
    public override void OnFeature(byte id) { if (id == 0x05) full = true; }
    public override byte[] Report()
    {
        var r = new byte[bluetooth ? 78 : 64];
        r[0] = (byte)(bluetooth && full ? 0x31 : 0x01);
        var c = r.AsSpan(bluetooth && full ? 2 : 1);
        c[0] = U8(Pose.Lx); c[1] = U8(Pose.Ly); c[2] = U8(Pose.Rx); c[3] = U8(Pose.Ry);
        if (bluetooth && !full) { PlayStationButtons(c[4..]); c[7] = (byte)Math.Round(Pose.Lt * 255); c[8] = (byte)Math.Round(Pose.Rt * 255); return r; }
        c[4] = (byte)Math.Round(Pose.Lt * 255); c[5] = (byte)Math.Round(Pose.Rt * 255); PlayStationButtons(c[7..]);
        Still(c[15..]); Touch(c[32..], 1920, 1080); c[52] = (byte)Math.Min(10, Pose.Battery / 10);
        if (bluetooth) Sign(r);
        return r;
    }
}

/// <summary>Xbox 360 through XInput: XINPUT_STATE instead of a HID report. Its HID twin (IG_) is listed too, as Windows does.</summary>
internal sealed class SimXbox() : SimPad("xbox", new(@"\\?\hid#vid_045e&pid_028e&ig_00#sim-xbox", 0x045e, 0x028e, "Controller (XBOX 360 For Windows)", "", 15, []))
{
    public (ushort Strong, ushort Weak) Motors; public int Vibrations;
    public override byte[] Report()
    {
        var r = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(r, Version + 1);
        int b = Bits("DPadUp", "DPadDown", "DPadLeft", "DPadRight", "Start", "Select", "L3", "R3", "L1", "R1", "Guide") | Bits("South", "East", "West", "North") << 12;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), (ushort)b);
        r[6] = (byte)Math.Round(Pose.Lt * 255); r[7] = (byte)Math.Round(Pose.Rt * 255);
        int at = 8; foreach (double v in new[] { Pose.Lx, -Pose.Ly, Pose.Rx, -Pose.Ry }) { BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(at), (short)Math.Round(v * 32767)); at += 2; }
        return r;
    }
}

internal sealed class SimSwitchPro : SimPad
{
    private readonly bool bluetooth; private int handshake;
    public SimSwitchPro(bool bluetooth) : base(bluetooth ? "switchbt" : "switch", Device(bluetooth ? "switchbt" : "switch", 0x057e, 0x2009, "Pro Controller", bluetooth, bluetooth ? 362 : 64)) { this.bluetooth = bluetooth; AnalogTriggers = false; HasBattery = !bluetooth; }
    public override void OnWrite(byte[] report) { base.OnWrite(report); if (report is [0x80, 0x02, ..]) handshake = 1; else if (report is [0x80, 0x04, ..] && handshake == 1) handshake = 2; }
    private int Triggers => (Pose.Lt > 0.5 ? 1 : 0) | (Pose.Rt > 0.5 ? 2 : 0);
    public override byte[] Report()
    {
        var r = new byte[64];
        if (bluetooth)
        {
            r[0] = 0x3F; r[1] = (byte)(Bits("South", "East", "West", "North", "L1", "R1", "L2", "R2") | Triggers << 6); r[2] = (byte)Bits("Select", "Start", "L3", "R3", "Guide"); r[3] = (byte)Hat(8);
            int at = 4; foreach (double v in new[] { Pose.Lx, Pose.Ly, Pose.Rx, Pose.Ry }) { BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(at), (ushort)Math.Round(v * 32767.5 + 32767.5)); at += 2; }
            return r;
        }
        if (handshake < 2) { r[0] = 0x81; r[1] = 0x02; return r; } // silent about the buttons until the handshake is complete
        r[0] = 0x30; r[2] = (byte)((Pose.Battery >= 90 ? 4 : Pose.Battery >= 70 ? 3 : Pose.Battery >= 40 ? 2 : Pose.Battery >= 10 ? 1 : 0) << 5 | 1);
        r[3] = (byte)(Bits("West", "North", "South", "East") | Bits("R1", "R2") << 6 | (Triggers & 2) << 6); r[4] = (byte)Bits("Select", "Start", "R3", "L3", "Guide");
        r[5] = (byte)(Bits("DPadDown", "DPadUp", "DPadRight", "DPadLeft") | Bits("L1", "L2") << 6 | (Triggers & 1) << 7);
        void Stick(int at, double x, double y) { int a = (int)Math.Round(2000 + x * 1500), b = (int)Math.Round(2000 - y * 1500); r[at] = (byte)a; r[at + 1] = (byte)(a >> 8 | (b & 0x0F) << 4); r[at + 2] = (byte)(b >> 4); }
        Stick(6, Pose.Lx, Pose.Ly); Stick(9, Pose.Rx, Pose.Ry);
        return r;
    }
}

/// <summary>A cheap DirectInput pad: X, Y, Z, Rz, a hat and 13 buttons in report 1, sent only on change.</summary>
internal sealed class SimGeneric : SimPad
{
    public SimGeneric() : base("generic", Device("generic", 0x0079, 0x0006, "Generic USB Joystick", false, 8, "", Fields)) { AnalogTriggers = false; HasBattery = false; }
    public static readonly HidField[] Fields = [new(1, 0x30, 1, 8, 8, 0, 255), new(1, 0x31, 1, 16, 8, 0, 255), new(1, 0x32, 1, 24, 8, 0, 255), new(1, 0x35, 1, 32, 8, 0, 255), new(1, 0x39, 1, 40, 4, 0, 7), .. Enumerable.Range(0, 13).Select(i => new HidField(9, i + 1, 1, 44 + i, 1, 0, 1))];
    public override bool OnlyChanges => true;
    public override byte[] Report()
    {
        int b = Hat(15) | (Bits("West", "South", "East", "North", "L1", "R1", "L2", "R2", "Select", "Start", "L3", "R3", "Guide") | (Pose.Lt > 0.5 ? 0x40 : 0) | (Pose.Rt > 0.5 ? 0x80 : 0)) << 4;
        return [1, U8(Pose.Lx), U8(Pose.Ly), U8(Pose.Rx), U8(Pose.Ry), (byte)b, (byte)(b >> 8), (byte)(b >> 16)];
    }
}

internal sealed class FakePadSource(params SimPad[] pads) : IPadSource
{
    public IReadOnlyList<SimPad> Pads => pads;
    private IEnumerable<SimPad> Present => pads.Where(p => p.Connected);
    private SimXbox? Xbox(int slot) => slot == 0 ? Present.OfType<SimXbox>().FirstOrDefault() : null;
    public IReadOnlyList<HidPad> ListHid() => Present.Select(p => p.Hid).OfType<HidPad>().ToList();
    public IPadDevice Open(string path) => new Device(Present.FirstOrDefault(p => p.Hid?.Path == path) ?? throw new IOException("not there"));
    public bool XInputState(int slot, Span<byte> state) { if (Xbox(slot) is not { } x) return false; x.Report().CopyTo(state); return true; }
    public (int Vid, int Pid)? XInputIds(int slot) => null; // as when the undocumented call is missing: the HID twin gives the ids
    public (int Type, int Level)? XInputBattery(int slot) => Xbox(slot) is { } x ? (2, x.Pose.Battery >= 90 ? 3 : x.Pose.Battery >= 40 ? 2 : x.Pose.Battery >= 10 ? 1 : 0) : null;
    public bool XInputVibrate(int slot, ushort strong, ushort weak) { if (Xbox(slot) is not { } x) return false; x.Motors = (strong, weak); x.Vibrations++; return true; }

    private sealed class Device : IPadDevice
    {
        private readonly SimPad pad; private int sent;
        public Device(SimPad pad) { this.pad = pad; sent = pad.Version; Interlocked.Increment(ref pad.Open); }
        public bool CanWrite => true;
        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            while (true)
            {
                await Task.Delay(4, ct);
                if (!pad.Connected) throw new IOException("unplugged");
                int now = pad.Version;
                if (pad.OnlyChanges && now == sent) continue;
                sent = now;
                var r = pad.Report(); r.CopyTo(buffer); return r.Length;
            }
        }
        public ValueTask<bool> WriteAsync(byte[] report, CancellationToken ct) { ct.ThrowIfCancellationRequested(); if (!pad.Connected) throw new IOException("unplugged"); pad.OnWrite(report); return new(true); }
        public void RequestFeature(byte reportId) => pad.OnFeature(reportId);
        public void Dispose() => Interlocked.Decrement(ref pad.Open);
    }
}
