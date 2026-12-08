// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

/// <summary>Emulation as Xbox: byte layouts, mapping, environment, profile and the start/stop cycle with fakes. No test opens /dev or creates a device.</summary>
public sealed class ControllerEmulationTests
{
    private static readonly GamepadInfo Ds4 = new("054c:09cc:aa", "Wireless Controller", 0x054c, 0x09cc, GamepadBus.Usb, GamepadFamily.PlayStation, "/dev/input/event20");
    private static readonly GamepadInfo Ds5 = new("054c:0ce6:bb", "DualSense", 0x054c, 0x0ce6, GamepadBus.Bluetooth, GamepadFamily.PlayStation, "/dev/input/event21");
    private static readonly GamepadInfo X360 = new("045e:028e:cc", "Xbox 360", 0x045e, 0x028e, GamepadBus.Usb, GamepadFamily.Xbox, "/dev/input/event22");

    // ---- byte builders / ioctl numbers ----
    [Fact]
    public void IoctlNumbersMatchTheKernelHeaders()
    {
        Assert.Equal(0x40045564u, (uint)Uinput.SetEvBit); Assert.Equal(0x40045565u, (uint)Uinput.SetKeyBit); Assert.Equal(0x40045567u, (uint)Uinput.SetAbsBit); Assert.Equal(0x4004556Bu, (uint)Uinput.SetFfBit);
        Assert.Equal(0x405C5503u, (uint)Uinput.DevSetup); Assert.Equal(0x401C5504u, (uint)Uinput.AbsSetup); Assert.Equal(0x5501u, (uint)Uinput.DevCreate); Assert.Equal(0x5502u, (uint)Uinput.DevDestroy);
        Assert.Equal(0xC06855C8u, (uint)Uinput.BeginFfUpload); Assert.Equal(0x406855C9u, (uint)Uinput.EndFfUpload); Assert.Equal(0xC00C55CAu, (uint)Uinput.BeginFfErase); Assert.Equal(0x400C55CBu, (uint)Uinput.EndFfErase);
        Assert.Equal(0x40044590u, (uint)Uinput.EviocGrab);
    }

    [Fact]
    public void SetupLayoutHasIdNameAndFfMax()
    {
        var b = Uinput.Setup("Microsoft X-Box 360 pad", 0x045e, 0x028e, 0x0110, 16);
        Assert.Equal(92, b.Length);
        Assert.Equal(3, BinaryPrimitives.ReadUInt16LittleEndian(b)); Assert.Equal(0x045e, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)));
        Assert.Equal(0x028e, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(4))); Assert.Equal(0x0110, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(6)));
        Assert.Equal("Microsoft X-Box 360 pad", Encoding.ASCII.GetString(b, 8, 23)); Assert.Equal(0, b[8 + 23]);
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(88)));
        Assert.Equal(79, Encoding.ASCII.GetString(Uinput.Setup(new string('x', 200), 1, 2, 3, 0), 8, 80).TrimEnd('\0').Length); // long names are cut, still NUL-terminated
    }

    [Fact]
    public void AbsSetupAndEventLayouts()
    {
        var a = Uinput.AbsSetupBytes(3, -32768, 32767, 16, 128);
        Assert.Equal(28, a.Length); Assert.Equal(3, BinaryPrimitives.ReadUInt16LittleEndian(a));
        Assert.Equal(-32768, BinaryPrimitives.ReadInt32LittleEndian(a.AsSpan(8))); Assert.Equal(32767, BinaryPrimitives.ReadInt32LittleEndian(a.AsSpan(12)));
        Assert.Equal(16, BinaryPrimitives.ReadInt32LittleEndian(a.AsSpan(16))); Assert.Equal(128, BinaryPrimitives.ReadInt32LittleEndian(a.AsSpan(20)));
        var e = InputEvent.Decode(Uinput.Event(3, 0x10, -1));
        Assert.Equal(new InputEvent(3, 0x10, -1), e);
        var batch = Uinput.Batch([new(1, 0x130, 1), new(3, 2, 255)]);
        Assert.Equal(72, batch.Length); Assert.Equal(new InputEvent(0, 0, 0), InputEvent.Decode(batch.AsSpan(48)));
    }

    [Fact]
    public void FfUploadAndEraseStructs()
    {
        var up = Uinput.FfUploadRequest(7); Assert.Equal(104, up.Length); Assert.Equal(7u, BinaryPrimitives.ReadUInt32LittleEndian(up));
        Uinput.SetRetval(up, -22); Assert.Equal(-22, BinaryPrimitives.ReadInt32LittleEndian(up.AsSpan(4)));
        var effect = new byte[48]; BinaryPrimitives.WriteUInt16LittleEndian(effect, 0x50); BinaryPrimitives.WriteInt16LittleEndian(effect.AsSpan(2), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(effect.AsSpan(10), 0); BinaryPrimitives.WriteUInt16LittleEndian(effect.AsSpan(16), 0x8000); effect.CopyTo(up, 8);
        Assert.Equal(0x50, BinaryPrimitives.ReadUInt16LittleEndian(Uinput.FfUploadEffect(up)));
        var fwd = Uinput.ForwardEffect(Uinput.FfUploadEffect(up), -1);
        Assert.Equal(-1, BinaryPrimitives.ReadInt16LittleEndian(fwd.AsSpan(2))); Assert.Equal(Uinput.MaxForwardedRumbleMs, BinaryPrimitives.ReadUInt16LittleEndian(fwd.AsSpan(10)));
        Assert.Equal(0x8000, BinaryPrimitives.ReadUInt16LittleEndian(fwd.AsSpan(16)));
        BinaryPrimitives.WriteUInt16LittleEndian(effect.AsSpan(10), 300); Assert.Equal(300, BinaryPrimitives.ReadUInt16LittleEndian(Uinput.ForwardEffect(effect, 2).AsSpan(10)));
        var er = Uinput.FfEraseRequest(9); BinaryPrimitives.WriteUInt32LittleEndian(er.AsSpan(8), 5);
        Assert.Equal(12, er.Length); Assert.Equal(5u, Uinput.FfEraseEffectId(er));
    }

    // ---- mapper ----
    private static GamepadState State(double lx = 0, double ly = 0, double rx = 0, double ry = 0, double? l2 = null, double? r2 = null, params string[] buttons) =>
        new(lx, ly, rx, ry, l2, r2, 0, 0, new HashSet<string>(buttons));

    [Fact]
    public void FaceButtonsMapToXpadCodes()
    {
        var m = new XboxMapper(0);
        var ev = m.Diff(State(buttons: [GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.Guide, GamepadButtons.L3, GamepadButtons.R3]));
        Assert.Equal(new ushort[] { 0x130, 0x131, 0x133, 0x134, 0x136, 0x137, 0x13a, 0x13b, 0x13c, 0x13d, 0x13e }.Order(), ev.Where(e => e.Type == 1 && e.Value == 1).Select(e => e.Code).Order());
        Assert.Empty(m.Diff(State(buttons: [GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.Guide, GamepadButtons.L3, GamepadButtons.R3]))); // only changes
        var up = m.Diff(State());
        Assert.Equal(11, up.Count(e => e.Type == 1 && e.Value == 0));
    }

    [Fact]
    public void SticksTriggersAndHatUseXpadRanges()
    {
        var m = new XboxMapper(0);
        var ev = m.Diff(State(1, -1, 0.5, 0, 1, 0.5, GamepadButtons.DPadLeft, GamepadButtons.DPadDown));
        int Val(ushort code) => ev.Single(e => e.Type == 3 && e.Code == code).Value;
        Assert.Equal(32767, Val(0)); Assert.Equal(-32768, Val(1)); Assert.Equal(16384, Val(3)); Assert.Equal(255, Val(2)); Assert.Equal(128, Val(5));
        Assert.Equal(-1, Val(0x10)); Assert.Equal(1, Val(0x11));
        Assert.DoesNotContain(ev, e => e.Code == 4); // ry stayed 0
    }

    [Fact]
    public void TriggerFallsBackToL2R2ButtonsAndDeadzoneZeroesSmallSticks()
    {
        var m = new XboxMapper(0.25);
        var ev = m.Diff(State(0.2, 0.1, 0.9, 0, null, null, GamepadButtons.L2));
        Assert.DoesNotContain(ev, e => e.Type == 3 && e.Code is 0 or 1); // inside the dead zone
        Assert.Equal(255, ev.Single(e => e.Type == 3 && e.Code == 2).Value);
        Assert.InRange(ev.Single(e => e.Type == 3 && e.Code == 3).Value, 1, 32767);
    }

    [Fact]
    public void AxisTableMatchesXpad()
    {
        Assert.Contains(XboxMapper.Axes, a => a is { Code: 0, Min: -32768, Max: 32767 }); Assert.Contains(XboxMapper.Axes, a => a is { Code: 2, Min: 0, Max: 255 }); Assert.Contains(XboxMapper.Axes, a => a is { Code: 0x10, Min: -1, Max: 1 });
        Assert.Equal(8, XboxMapper.Axes.Count);
    }

    // ---- model: identity, env, profile ----
    [Fact]
    public void IdentitiesAndDeadzone()
    {
        var x = ControllerEmulationModel.Identity("xbox360")!; Assert.Equal((0x045e, 0x028e, "Microsoft X-Box 360 pad"), (x.Vid, x.Pid, x.Name));
        var o = ControllerEmulationModel.Identity("xboxone")!; Assert.Equal((0x045e, 0x02ea, "Microsoft Xbox One Controller"), (o.Vid, o.Pid, o.Name));
        Assert.Null(ControllerEmulationModel.Identity(null)); Assert.Null(ControllerEmulationModel.Identity("ps5"));
        Assert.Equal(0, ControllerEmulationModel.ClampDeadzone(null)); Assert.Equal(0.5, ControllerEmulationModel.ClampDeadzone(3)); Assert.Equal(0, ControllerEmulationModel.ClampDeadzone(double.NaN)); Assert.Equal(0, ControllerEmulationModel.ClampDeadzone(-1));
    }

    [Fact]
    public void EnvironmentHidesTheRealPadsFromSdl()
    {
        var env = ControllerEmulationModel.Environment([Ds4, Ds5, Ds4]);
        Assert.Equal("0x054c/0x09cc,0x054c/0x0ce6", env.Single(e => e.Key == "SDL_GAMECONTROLLER_IGNORE_DEVICES").Value);
        Assert.Equal("0", env.Single(e => e.Key == "SDL_JOYSTICK_HIDAPI").Value);
        Assert.Empty(ControllerEmulationModel.Environment([]));
    }

    [Fact]
    public void ProfileRoundTripAndOldJson()
    {
        var p = new GameProfile { EmulateAs = "xbox360", ControllerDeadzone = 0.12, SessionEnvironment = [new("A", "b")] };
        string json = JsonSerializer.Serialize(p);
        Assert.DoesNotContain("SessionEnvironment", json);
        var back = JsonSerializer.Deserialize<GameProfile>(json)!;
        Assert.Equal("xbox360", back.EmulateAs); Assert.Equal(0.12, back.ControllerDeadzone); Assert.Null(back.SessionEnvironment);
        var old = JsonSerializer.Deserialize<GameProfile>("{\"GameMode\":true,\"Extra\":\"-x\"}")!;
        Assert.Null(old.EmulateAs); Assert.Null(old.ControllerDeadzone); Assert.True(old.GameMode);
        Assert.Equal("xboxone", p.Clone().EmulateAs is { } ? "xboxone" : "");
        var future = JsonSerializer.Deserialize<GameProfile>("{\"EmulateAs\":\"xboxone\",\"Newer\":1}")!; Assert.Contains("Newer", JsonSerializer.Serialize(future));
    }

    [Fact]
    public void SessionEnvironmentReachesTheLaunchCommand()
    {
        var p = new GameProfile { SessionEnvironment = ControllerEmulationModel.Environment([Ds4]) };
        var cmd = LinuxGameLauncher.BuildManual("/games/run.sh", p, "", "Intel", _ => null);
        Assert.Contains(cmd.Environment, e => e.Key == "SDL_JOYSTICK_HIDAPI" && e.Value == "0");
        Assert.DoesNotContain(LinuxGameLauncher.BuildManual("/games/run.sh", new GameProfile(), "", "Intel", _ => null).Environment, e => e.Key == "SDL_JOYSTICK_HIDAPI");
    }

    // ---- service with fakes ----
    private sealed class FakePad : IEmulatedPad { public bool Disposed; public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; } }

    [Fact]
    public async Task NoUinputAccessAndNoPadsAreReportedWithoutOpening()
    {
        int opened = 0;
        var noAccess = new ControllerEmulation(() => [Ds4], () => false, (_, _, _) => { opened++; return new FakePad(); });
        var h = await noAccess.StartAsync("xbox360", null, CancellationToken.None);
        Assert.Equal(EmulationStatus.NoUinputAccess, h.Status); Assert.NotEmpty(h.Reason);
        var onlyXbox = new ControllerEmulation(() => [X360], () => true, (_, _, _) => { opened++; return new FakePad(); });
        h = await onlyXbox.StartAsync("xbox360", null, CancellationToken.None); Assert.Equal(EmulationStatus.NoPads, h.Status);
        h = await new ControllerEmulation(() => [], () => true, (_, _, _) => new FakePad()).StartAsync("xbox360", null, CancellationToken.None); Assert.Equal(EmulationStatus.NoPads, h.Status);
        h = await onlyXbox.StartAsync("nope", null, CancellationToken.None); Assert.Equal(EmulationStatus.Failed, h.Status);
        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task EachNonXboxPadGetsItsOwnVirtualPadAndDisposeReleasesAll()
    {
        var pads = new List<FakePad>(); var asked = new List<(GamepadInfo, EmulationIdentity, ControllerCorrections)>();
        var svc = new ControllerEmulation(() => [Ds4, X360, Ds5], () => true, (g, id, dz) => { asked.Add((g, id, dz)); var p = new FakePad(); pads.Add(p); return p; });
        var h = await svc.StartAsync("xboxone", ControllerCorrections.None, CancellationToken.None);
        Assert.Equal(EmulationStatus.Active, h.Status); Assert.Equal(2, pads.Count);
        Assert.Equal(["Wireless Controller", "DualSense"], asked.Select(a => a.Item1.Name)); Assert.All(asked, a => { Assert.Equal("xboxone", a.Item2.Id); Assert.Equal(0, a.Item3.Deadzone); });
        Assert.Equal(2, ControllerEmulation.ActivePads.Count(n => n is "Wireless Controller" or "DualSense"));
        await h.DisposeAsync(); await h.DisposeAsync();
        Assert.All(pads, p => Assert.True(p.Disposed)); Assert.DoesNotContain("DualSense", ControllerEmulation.ActivePads);
    }

    [Fact]
    public async Task CancellationDisposesAndAFailureReleasesWhatWasOpened()
    {
        var pad = new FakePad(); using var cts = new CancellationTokenSource();
        var h = await new ControllerEmulation(() => [Ds4], () => true, (_, _, _) => pad).StartAsync("xbox360", null, cts.Token);
        Assert.False(pad.Disposed); cts.Cancel();
        for (int i = 0; i < 100 && !pad.Disposed; i++) await Task.Delay(10);
        Assert.True(pad.Disposed);
        var first = new FakePad(); int n = 0;
        var h2 = await new ControllerEmulation(() => [Ds4, Ds5], () => true, (_, _, _) => n++ == 0 ? first : throw new IOException("recusou")).StartAsync("xbox360", null, CancellationToken.None);
        Assert.Equal(EmulationStatus.Failed, h2.Status); Assert.Equal("recusou", h2.Reason); Assert.True(first.Disposed);
    }
}
