// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GamepadTests
{
    private sealed class FakeFs : IGamepadFs
    {
        public Dictionary<string, string> Files = [];
        public Dictionary<string, string> Links = [];
        public HashSet<string> Writable = [];
        public Dictionary<string, string> Written = [];
        public string? ReadText(string path) => Files.GetValueOrDefault(path);
        public IReadOnlyList<string> List(string dir) => Files.Keys.Concat(Links.Keys).Where(k => k.StartsWith(dir + "/") && k[(dir.Length + 1)..].IndexOf('/') < 0).Distinct().ToArray();
        public string? ResolveLink(string path) => Links.GetValueOrDefault(path);
        public bool IsWritable(string path) => Writable.Contains(path);
        public void WriteText(string path, string text) => Written[path] = text;
    }

    private static string Bitmap(params int[] bits)
    {
        int words = bits.Length == 0 ? 1 : bits.Max() / 64 + 1;
        var w = new ulong[words];
        foreach (int b in bits) w[b / 64] |= 1UL << (b % 64);
        return string.Join(' ', w.Reverse().Select(x => x.ToString("x")));
    }
    private static readonly int[] PadKeys = [0x130, 0x131, 0x133, 0x134, 0x136, 0x137, 0x13a, 0x13b, 0x13c, 0x13d, 0x13e];

    private static string Block(int bus, string vid, string pid, string name, string phys, string uniq, string handlers, int[] key, int[] abs) =>
        $"I: Bus={bus:x4} Vendor={vid} Product={pid} Version=0111\nN: Name=\"{name}\"\nP: Phys={phys}\nS: Sysfs=/devices/x\nU: Uniq={uniq}\nH: Handlers={handlers}\nB: PROP=0\nB: EV=1b\nB: KEY={Bitmap(key)}\nB: ABS={Bitmap(abs)}\n\n";

    private static string Proc =>
        Block(3, "054c", "0ce6", "DualSense Wireless Controller", "usb-0000:00:14.0-2/input3", "", "event20 js0", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
        Block(3, "054c", "0ce6", "DualSense Wireless Controller Motion Sensors", "usb-0000:00:14.0-2/input3", "", "event21", [], [0, 1, 2, 3, 4, 5]) +
        Block(3, "054c", "0ce6", "DualSense Wireless Controller Touchpad", "usb-0000:00:14.0-2/input3", "", "event22 mouse4", [0x110, 0x14a], [0, 1, 0x2f, 0x35, 0x36, 0x39]) +
        Block(3, "045e", "0b12", "Microsoft Xbox Controller", "usb-0000:00:14.0-3/input0", "", "event23 js1", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
        Block(3, "054c", "05c4", "Sony Interactive Entertainment Wireless Controller", "usb-0000:00:14.0-4/input0", "", "event24 js2", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
        Block(5, "054c", "09cc", "Wireless Controller", "e8:47:3a:11:22:33", "e8:47:3a:11:22:33", "event25 js3", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
        Block(5, "054c", "09cc", "Wireless Controller Motion Sensors", "e8:47:3a:11:22:33", "e8:47:3a:11:22:33", "event26", [], [0, 1, 2, 3, 4, 5]) +
        Block(5, "054c", "09cc", "Wireless Controller Touchpad", "e8:47:3a:11:22:33", "e8:47:3a:11:22:33", "event27 mouse5", [0x110, 0x14a], [0, 1, 0x2f, 0x35, 0x36, 0x39]) +
        Block(3, "045e", "028e", "Microsoft X-Box 360 pad", "usb-0000:00:14.0-5/input0", "", "event28 js4", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
        Block(17, "0001", "0001", "AT Translated Set 2 keyboard", "isa0060/serio0/input0", "", "sysrq kbd leds event3", [1, 30, 48], []);

    private static FakeFs Fs() { var f = new FakeFs(); f.Files["/proc/bus/input/devices"] = Proc; return f; }

    [Fact]
    public void ListsOnlyGamepadsNotSensorsTouchpadsOrKeyboards()
    {
        var pads = LinuxGamepads.Enumerate(Fs());
        Assert.Equal(["event20", "event23", "event24", "event25", "event28"], pads.Select(p => Path.GetFileName(p.EventPath)));
        var ds = pads[0];
        Assert.Equal(GamepadFamily.PlayStation, ds.Family); Assert.Equal(GamepadBus.Usb, ds.Bus); Assert.Equal(0x0ce6, ds.Pid);
        Assert.Equal(GamepadFamily.Xbox, pads[1].Family);
        var ds4bt = pads[3];
        Assert.Equal(GamepadBus.Bluetooth, ds4bt.Bus); Assert.Equal("054c:09cc:e8:47:3a:11:22:33", ds4bt.Id);
        Assert.Equal(GamepadFamily.Xbox, pads[4].Family); Assert.Equal(0x028e, pads[4].Pid);
        Assert.Equal(pads.Count, pads.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void OnePhysicalPadOnTwoNodesIsOneCardAndOwnVirtualDevicesAreHidden()
    {
        var all = Proc +
            Block(5, "054c", "09cc", "Wireless Controller", "e8:47:3a:11:22:33", "e8:47:3a:11:22:33", "event30 js9", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
            Block(3, "045e", "028e", "Microsoft X-Box 360 pad", "ilmenyx-virtual", "", "event40 js10", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]) +
            Block(3, "045e", "028e", "Microsoft X-Box 360 pad", "usb-0000:00:14.0-6/input0", "", "event29 js11", PadKeys, [0, 1, 2, 3, 4, 5, 0x10, 0x11]);
        var f = new FakeFs(); f.Files["/proc/bus/input/devices"] = all;
        var pads = LinuxGamepads.Enumerate(f);
        Assert.Single(pads, p => p.Pid == 0x09cc);
        Assert.Equal("/dev/input/event25", pads.Single(p => p.Pid == 0x09cc).EventPath); // the lowest event number wins
        Assert.DoesNotContain(pads, p => p.EventPath.EndsWith("event40")); // virtual
        Assert.Equal(2, pads.Count(p => p.Pid == 0x028e)); // no uniq: two cables are two pads
        // Siblings still link to the surviving node.
        Assert.Equal("/dev/input/event27", pads.Single(p => p.Pid == 0x09cc).TouchpadPath);
    }

    [Fact]
    public void LinksTouchpadAndMotionSiblingsToTheirPad()
    {
        var pads = LinuxGamepads.Enumerate(Fs());
        Assert.Equal("/dev/input/event22", pads[0].TouchpadPath); Assert.Equal("/dev/input/event21", pads[0].MotionPath); // USB: same phys
        Assert.Equal("/dev/input/event27", pads[3].TouchpadPath); Assert.Equal("/dev/input/event26", pads[3].MotionPath); // Bluetooth: same uniq
        Assert.Null(pads[1].TouchpadPath); Assert.Null(pads[1].MotionPath); Assert.Null(pads[2].MotionPath);
    }

    [Fact]
    public void UdevDataMustAgreeWhenPresent()
    {
        var fs = Fs();
        fs.Files["/run/udev/data/c13:84"] = "E:ID_INPUT=1\nE:ID_INPUT_JOYSTICK=1\n"; // event20
        fs.Files["/run/udev/data/c13:87"] = "E:ID_INPUT=1\nE:ID_INPUT_KEY=1\n"; // event23: not a joystick for udev
        var ids = LinuxGamepads.Enumerate(fs).Select(p => Path.GetFileName(p.EventPath)).ToArray();
        Assert.Contains("event20", ids); Assert.DoesNotContain("event23", ids); Assert.Contains("event24", ids);
    }

    [Theory]
    [InlineData(0x045e, GamepadFamily.Xbox)] [InlineData(0x054c, GamepadFamily.PlayStation)] [InlineData(0x057e, GamepadFamily.Nintendo)] [InlineData(0x1234, GamepadFamily.Generic)]
    public void FamilyByVendor(int vid, GamepadFamily f) => Assert.Equal(f, GamepadInfo.FamilyFor(vid));

    [Fact]
    public void DecodesInputEventBytes()
    {
        var b = new byte[24];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16), 3); BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), 0x11); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20), -1);
        Assert.Equal(new InputEvent(3, 0x11, -1), InputEvent.Decode(b));
    }

    private static InputEvent Abs(int code, int v) => new(3, (ushort)code, v);
    private static InputEvent Key(int code, int v) => new(1, (ushort)code, v);

    [Fact]
    public void XpadFaceButtonsSwapXAndY()
    {
        var r = new Dictionary<int, AbsRange> { [0] = new(0, -32768, 32767, 128) };
        var xbox = new GamepadAccumulator(r, xpadFace: true); xbox.Apply(Key(0x133, 1));
        Assert.Contains("West", xbox.Snapshot().Buttons);
        var ps = new GamepadAccumulator(r); ps.Apply(Key(0x133, 1));
        Assert.Contains("North", ps.Snapshot().Buttons);
    }

    [Fact]
    public void Xbox360LayoutTriggersAreZRzAndDpadIsHat()
    {
        var r = new Dictionary<int, AbsRange> { [0] = new(0, -32768, 32767, 128), [1] = new(0, -32768, 32767, 128), [2] = new(0, 0, 255, 0), [3] = new(0, -32768, 32767, 128), [4] = new(0, -32768, 32767, 128), [5] = new(0, 0, 255, 0) };
        var acc = new GamepadAccumulator(r);
        acc.Apply(Abs(2, 255)); acc.Apply(Abs(0, 32767)); acc.Apply(Abs(4, -32768)); acc.Apply(Abs(0x10, -1)); acc.Apply(Key(0x130, 1)); acc.Apply(Key(0x13c, 1));
        var s = acc.Snapshot();
        Assert.Equal(1, s.LeftTrigger); Assert.Equal(0, s.RightTrigger); Assert.Equal(1, s.LeftX!.Value, 3); Assert.Equal(-1, s.RightY!.Value, 3);
        Assert.Contains("DPadLeft", s.Buttons); Assert.Contains("South", s.Buttons); Assert.Contains("Guide", s.Buttons);
        acc.Apply(Key(0x130, 0)); Assert.DoesNotContain("South", acc.Snapshot().Buttons);
    }

    [Fact]
    public void GenericPadWithoutRxRyUsesZRzAsRightStick()
    {
        var r = new Dictionary<int, AbsRange> { [0] = new(128, 0, 255, 0), [1] = new(128, 0, 255, 0), [2] = new(128, 0, 255, 0), [5] = new(128, 0, 255, 0) };
        var acc = new GamepadAccumulator(r);
        acc.Apply(Abs(2, 0)); acc.Apply(Abs(5, 255));
        var s = acc.Snapshot();
        Assert.Equal(-1, s.RightX!.Value, 2); Assert.Equal(1, s.RightY!.Value, 2); Assert.Null(s.LeftTrigger); Assert.Null(s.RightTrigger);
    }

    [Fact]
    public void InitialKeyBitmapAndAbsValuesShowImmediately()
    {
        var r = new Dictionary<int, AbsRange> { [0] = new(32767, -32768, 32767, 0), [1] = new(0, -32768, 32767, 0) };
        var acc = new GamepadAccumulator(r);
        var bm = new byte[96]; bm[0x130 / 8] |= 1 << (0x130 % 8); bm[0x13b / 8] |= 1 << (0x13b % 8);
        acc.ApplyKeyBitmap(bm);
        var s = acc.Snapshot();
        Assert.Contains("South", s.Buttons); Assert.Contains("Start", s.Buttons); Assert.DoesNotContain("East", s.Buttons);
        Assert.Equal(1, s.LeftX!.Value, 3);
        acc.ApplyKeyBitmap(new byte[96]); Assert.False(acc.Snapshot().AnyButton);
    }

    [Fact]
    public void MissingAxisStaysNull()
    {
        var s = new GamepadAccumulator(new Dictionary<int, AbsRange> { [0] = new(0, -100, 100, 0) }).Snapshot();
        Assert.NotNull(s.LeftX); Assert.Null(s.LeftY); Assert.Null(s.LeftTrigger); Assert.Null(s.DPadX);
    }

    [Fact]
    public void NormalizeHonorsFlatAndRange()
    {
        Assert.Equal(0, GamepadMath.Normalize(10, -100, 100, 15));
        Assert.Equal(1, GamepadMath.Normalize(100, -100, 100, 15)); Assert.Equal(-1, GamepadMath.Normalize(-100, -100, 100, 15));
        Assert.Equal(0, GamepadMath.Normalize(127.5, 0, 255, 0), 3);
        Assert.Equal(0, GamepadMath.Normalize(5, 10, 10, 0));
        Assert.Equal(0.5, GamepadMath.NormalizeTrigger(127.5, 0, 255), 3);
    }

    [Fact]
    public void DeadzoneIsRadial()
    {
        Assert.Equal((0.0, 0.0), GamepadMath.ApplyDeadzone(0.1, 0.1, 0.2));
        var (x, y) = GamepadMath.ApplyDeadzone(1, 0, 0.2); Assert.Equal(1, x, 6); Assert.Equal(0, y, 6);
        var (hx, _) = GamepadMath.ApplyDeadzone(0.6, 0, 0.2); Assert.Equal(0.5, hx, 6);
    }

    [Fact]
    public void CircularityCircleVsSquare()
    {
        var circle = Enumerable.Range(0, 360).Select(i => (Math.Cos(i * Math.PI / 180), Math.Sin(i * Math.PI / 180))).ToList();
        Assert.True(GamepadMath.Circularity(circle) > 0.99);
        var square = circle.Select(p => { double m = Math.Max(Math.Abs(p.Item1), Math.Abs(p.Item2)); return (p.Item1 / m, p.Item2 / m); }).ToList();
        double c = GamepadMath.Circularity(square)!.Value;
        Assert.InRange(c, 0.65, 0.85);
        Assert.Null(GamepadMath.Circularity([(1, 0)]));
    }

    [Fact]
    public void DriftDetectorVerdicts()
    {
        var d = new DriftDetector(0.15, 10);
        for (int i = 0; i < 50; i++) Assert.Equal(DriftVerdict.None, d.Feed(0.02, -0.03, false));
        for (int i = 0; i < 4; i++) d.Feed(0.3, 0, false);
        Assert.Equal(DriftVerdict.None, d.Verdict);
        for (int i = 0; i < 2; i++) d.Feed(0.3, 0, false);
        Assert.Equal(DriftVerdict.Possible, d.Verdict);
        for (int i = 0; i < 10; i++) d.Feed(0.3, 0, false);
        Assert.Equal(DriftVerdict.Drift, d.Verdict); Assert.Equal(0.3, d.Offset.X, 6);
        Assert.Equal(DriftVerdict.None, d.Feed(0.3, 0, true));
    }

    private const string Dev = "/sys/devices/pci0/usb1/0003:054C:0CE6.0005";
    private static FakeFs Sys()
    {
        var f = Fs();
        f.Links["/sys/class/input/event20"] = Dev + "/input/input9/event20";
        f.Links["/sys/class/power_supply/ps-controller-battery-aa"] = Dev + "/power_supply/ps-controller-battery-aa";
        f.Files["/sys/class/power_supply/ps-controller-battery-aa/scope"] = "Device\n";
        f.Files["/sys/class/power_supply/ps-controller-battery-aa/capacity"] = "73\n";
        f.Files["/sys/class/power_supply/ps-controller-battery-aa/status"] = "Discharging\n";
        f.Links["/sys/class/power_supply/BAT0"] = "/sys/devices/LNXSYSTM:00/ACPI0003:00/power_supply/BAT0";
        f.Files["/sys/class/power_supply/BAT0/scope"] = "System\n"; f.Files["/sys/class/power_supply/BAT0/capacity"] = "99\n";
        f.Links["/sys/class/leds/input9:rgb:indicator"] = Dev + "/leds/input9:rgb:indicator";
        f.Files["/sys/class/leds/input9:rgb:indicator/multi_intensity"] = "0 0 255\n";
        f.Links["/sys/class/leds/input99:rgb:indicator"] = "/sys/devices/other/leds/input99:rgb:indicator";
        f.Files["/sys/class/leds/input99:rgb:indicator/multi_intensity"] = "1 1 1\n";
        return f;
    }

    [Fact]
    public void BatteryFromDeviceScopeSupplyOfThisController()
    {
        var fs = Sys(); var ds = LinuxGamepads.Enumerate(fs)[0];
        var b = LinuxGamepads.ReadBattery(fs, ds)!;
        Assert.Equal(73, b.Percent); Assert.Equal("Discharging", b.Status);
        Assert.Null(LinuxGamepads.ReadBattery(fs, LinuxGamepads.Enumerate(fs)[1])); // Xbox pad: none belongs
    }

    [Fact]
    public void LightIsReadOnlyUnlessFileWritable()
    {
        var fs = Sys(); var ds = LinuxGamepads.Enumerate(fs)[0];
        var l = LinuxGamepads.ReadLight(fs, ds)!;
        Assert.Equal((0, 0, 255), (l.Red, l.Green, l.Blue)); Assert.False(l.CanWrite);
        Assert.False(LinuxGamepads.SetLight(fs, ds, 255, 0, 0)); Assert.Empty(fs.Written);
        fs.Writable.Add("/sys/class/leds/input9:rgb:indicator/multi_intensity");
        Assert.True(LinuxGamepads.ReadLight(fs, ds)!.CanWrite);
        Assert.True(LinuxGamepads.SetLight(fs, ds, 300, 0, 7)); Assert.Equal("255 0 7", fs.Written.Single().Value);
        Assert.Null(LinuxGamepads.ReadLight(fs, LinuxGamepads.Enumerate(fs)[1]));
    }

    [Fact]
    public void DualShock4SplitLedsAreScaledAndWrittenOnlyWhenAllThreeAreWritable()
    {
        var fs = Sys(); var ds = LinuxGamepads.Enumerate(fs)[0];
        fs.Links.Remove("/sys/class/leds/input9:rgb:indicator"); fs.Files.Remove("/sys/class/leds/input9:rgb:indicator/multi_intensity");
        foreach (var (c, v) in new[] { ("red", "0"), ("green", "0"), ("blue", "64") })
        {
            fs.Links[$"/sys/class/leds/input9:{c}"] = Dev + $"/leds/input9:{c}";
            fs.Files[$"/sys/class/leds/input9:{c}/brightness"] = v + "\n"; fs.Files[$"/sys/class/leds/input9:{c}/max_brightness"] = "255\n";
        }
        var l = LinuxGamepads.ReadLight(fs, ds)!;
        Assert.Equal((0, 0, 64), (l.Red, l.Green, l.Blue)); Assert.False(l.CanWrite);
        Assert.False(LinuxGamepads.SetLight(fs, ds, 255, 0, 0)); Assert.Empty(fs.Written);
        fs.Writable.Add("/sys/class/leds/input9:red/brightness"); fs.Writable.Add("/sys/class/leds/input9:green/brightness");
        Assert.False(LinuxGamepads.ReadLight(fs, ds)!.CanWrite);
        fs.Writable.Add("/sys/class/leds/input9:blue/brightness");
        Assert.True(LinuxGamepads.ReadLight(fs, ds)!.CanWrite);
        Assert.True(LinuxGamepads.SetLight(fs, ds, 255, 0, 7));
        Assert.Equal(["255", "0", "7"], new[] { "red", "green", "blue" }.Select(c => fs.Written[$"/sys/class/leds/input9:{c}/brightness"]));
        Assert.Null(LinuxGamepads.ReadLight(fs, LinuxGamepads.Enumerate(fs)[1])); // another pad (no input9 folder above its event node)
    }
}
