// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

/// <summary>Per-game corrections: button remap, dead zone + response curve, profile JSON, the "run the pipeline" decision and the cover badge. No device is opened.</summary>
public sealed class ControllerCorrectionsTests
{
    private static readonly GamepadInfo Ds4 = new("054c:09cc:aa", "Wireless Controller", 0x054c, 0x09cc, GamepadBus.Usb, GamepadFamily.PlayStation, "/dev/input/event20");
    private static readonly GamepadInfo X360 = new("045e:028e:cc", "Xbox 360", 0x045e, 0x028e, GamepadBus.Usb, GamepadFamily.Xbox, "/dev/input/event22");
    private static GamepadState Pressed(params string[] b) => GamepadState.Empty with { Buttons = new HashSet<string>(b) };
    private static readonly Dictionary<string, string> SwapAb = new() { [GamepadButtons.South] = GamepadButtons.East, [GamepadButtons.East] = GamepadButtons.South };

    [Fact]
    public void RemapMovesButtonsAndLeavesTheRest()
    {
        var r = GamepadButtons.Remap(new HashSet<string> { "South", "L2", "DPadUp", "West" }, SwapAb);
        Assert.Equal(new[] { "DPadUp", "East", "L2", "West" }, r.OrderBy(x => x).ToArray());
        Assert.Contains("East", GamepadButtons.Remap(new HashSet<string> { "South", "East" }, new Dictionary<string, string> { ["South"] = "East" })); // two sources, one target
    }

    [Fact]
    public void MapperEmitsTheRemappedKeyCodes()
    {
        var m = new XboxMapper(ControllerCorrections.Of(null, null, SwapAb));
        var ev = m.Diff(Pressed("South"));
        Assert.Single(ev, e => e.Type == Uinput.EvKey); Assert.Equal(0x131, ev.Single(e => e.Type == Uinput.EvKey).Code); // South arrives as B (BTN_EAST)
        Assert.Equal(0x130, new XboxMapper(ControllerCorrections.Of(null, null, SwapAb)).Diff(Pressed("East")).Single(e => e.Type == Uinput.EvKey).Code);
        Assert.Equal(0x130, new XboxMapper(0.1).Diff(Pressed("South")).Single(e => e.Type == Uinput.EvKey).Code); // none: unchanged
    }

    [Fact]
    public void CorrectionsDropInvalidEntries()
    {
        var c = ControllerCorrections.Of(0.9, "bogus", new Dictionary<string, string> { ["South"] = "South", ["L2"] = "East", ["Nope"] = "East", ["West"] = "North" });
        Assert.Equal(0.5, c.Deadzone); Assert.Equal(ResponseCurves.Linear, c.Curve); Assert.Equal(new Dictionary<string, string> { ["West"] = "North" }, c.Remap);
        Assert.False(ControllerCorrections.None.IsActive); Assert.False(ControllerCorrections.Of(0, "linear", new Dictionary<string, string>()).IsActive);
        Assert.True(ControllerCorrections.Of(0, "suave", null).IsActive);
    }

    [Fact]
    public void SwapPresetTogglesBothWays()
    {
        var s = ControllerEmulationModel.Swap(null, "South", "East");
        Assert.Equal("East", s["South"]); Assert.Equal("South", s["East"]);
        Assert.Empty(ControllerEmulationModel.Swap(s, "South", "East"));
    }

    [Fact]
    public void DeadzoneAndCurveMath()
    {
        Assert.Equal((0, 0), GamepadMath.ApplyResponse(0.05, 0.05, 0.1, "linear"));              // inside the dead zone
        var (x, y) = GamepadMath.ApplyResponse(1, 0, 0.2, "suave"); Assert.Equal(1, x, 6); Assert.Equal(0, y, 6); // full range kept
        (x, y) = GamepadMath.ApplyResponse(-0.6, -0.8, 0.3, "agressiva"); Assert.Equal(-0.6, x, 6); Assert.Equal(-0.8, y, 6); // magnitude 1 stays 1, direction kept
        var (sx, _) = GamepadMath.ApplyResponse(0.5, 0, 0, "suave"); Assert.Equal(0.25, sx, 6);
        var (ax, _) = GamepadMath.ApplyResponse(0.25, 0, 0, "agressiva"); Assert.Equal(0.5, ax, 6);
        var (lx, _) = GamepadMath.ApplyResponse(0.5, 0, 0.1, "linear"); Assert.Equal(0.4 / 0.9, lx, 6);
        var (ex, ey) = GamepadMath.ApplyResponse(2, 2, 0.1, "suave"); Assert.True(Math.Sqrt(ex * ex + ey * ey) <= 1.0000001); // out-of-range input never exceeds 1
        Assert.Equal((0, 0), GamepadMath.ApplyResponse(0, 0, 0, "agressiva"));
        Assert.Equal(0, GamepadMath.Curve(0, "agressiva")); Assert.Equal(1, GamepadMath.Curve(1, "suave"));
    }

    [Fact]
    public void MapperAppliesDeadzoneAndCurveToBothSticks()
    {
        var m = new XboxMapper(ControllerCorrections.Of(0.2, "suave", null));
        var ev = m.Diff(GamepadState.Empty with { LeftX = 0.1, RightX = 1.0, RightY = 0 });
        Assert.DoesNotContain(ev, e => e.Type == Uinput.EvAbs && e.Code == XboxMapper.AbsX); // inside the dead zone: stays 0
        Assert.Equal(32767, ev.Single(e => e.Type == Uinput.EvAbs && e.Code == XboxMapper.AbsRx).Value);
    }

    [Fact]
    public void ProfileRoundTripAndOldJson()
    {
        var p = new GameProfile { EmulateAs = "xbox360", ControllerDeadzone = 0.1, ResponseCurve = "suave", ButtonRemap = SwapAb };
        var back = JsonSerializer.Deserialize<GameProfile>(JsonSerializer.Serialize(p))!;
        Assert.Equal("suave", back.ResponseCurve); Assert.Equal(SwapAb, back.ButtonRemap); Assert.DoesNotContain("Corrections", JsonSerializer.Serialize(p));
        Assert.Equal(SwapAb, p.Clone().ButtonRemap);
        var old = JsonSerializer.Deserialize<GameProfile>("{\"EmulateAs\":\"xbox360\",\"ControllerDeadzone\":0.2}")!;
        Assert.Null(old.ResponseCurve); Assert.Null(old.ButtonRemap); Assert.Equal(0.2, old.Corrections.Deadzone); Assert.Empty(old.Corrections.Remap);
    }

    [Fact]
    public void DecisionToRunThePipeline()
    {
        Assert.False(ControllerEmulationModel.ShouldRun(null, ControllerCorrections.None));
        Assert.True(ControllerEmulationModel.ShouldRun("xbox360", ControllerCorrections.None));
        Assert.True(ControllerEmulationModel.ShouldRun(null, ControllerCorrections.Of(0.1, null, null)));
        Assert.Empty(ControllerEmulationModel.Plan([X360], null, ControllerCorrections.None));
        Assert.Empty(ControllerEmulationModel.Plan([X360], "xbox360", ControllerCorrections.None)); // Xbox pad, emulation only: nothing to do
        var plan = ControllerEmulationModel.Plan([X360, Ds4], null, ControllerCorrections.Of(null, "agressiva", null));
        var only = Assert.Single(plan); Assert.Equal(X360, only.Pad); Assert.Equal((0x045e, 0x028e), (only.Identity.Vid, only.Identity.Pid)); // a 360 stays a 360
        Assert.Equal(2, ControllerEmulationModel.Plan([X360, Ds4], "xbox360", ControllerCorrections.Of(0.1, null, null)).Count);
    }

    [Fact]
    public async Task XboxPadWithCorrectionsOpensAVirtualPadAndWithNothingDoesNot()
    {
        int opened = 0; EmulationIdentity? idn = null;
        var svc = new ControllerEmulation(() => [X360], () => true, (_, id, _) => { opened++; idn = id; return new Fake(); });
        Assert.Equal(EmulationStatus.Failed, (await svc.StartAsync(null, ControllerCorrections.None, CancellationToken.None)).Status); Assert.Equal(0, opened);
        await using var h = await svc.StartAsync(null, ControllerCorrections.Of(null, null, SwapAb), CancellationToken.None);
        Assert.Equal(EmulationStatus.Active, h.Status); Assert.Equal(1, opened); Assert.Equal(0x028e, idn!.Pid);
    }
    private sealed class Fake : IEmulatedPad { public ValueTask DisposeAsync() => ValueTask.CompletedTask; }

    [Fact]
    public void EnvironmentSkipsXboxPads()
    {
        Assert.Empty(ControllerEmulationModel.Environment([X360]));
        Assert.Equal("0x054c/0x09cc", ControllerEmulationModel.Environment([X360, Ds4]).Single(e => e.Key == "SDL_GAMECONTROLLER_IGNORE_DEVICES").Value);
    }

    [Fact]
    public void BadgeShowsOnlyWhenSomethingIsConfiguredAndNotOnSteam()
    {
        Assert.Null(ControllerEmulationModel.BadgeText(null, false)); Assert.Null(ControllerEmulationModel.BadgeText(new GameProfile(), false));
        Assert.Null(ControllerEmulationModel.BadgeText(new GameProfile { EmulateAs = "xbox360" }, true));
        Assert.Equal("Controle configurado: Xbox 360, botões remapeados", ControllerEmulationModel.BadgeText(new GameProfile { EmulateAs = "xbox360", ButtonRemap = SwapAb }, false));
        var cfg = new GameProfile { ButtonRemap = SwapAb };
        Assert.Equal("Controle configurado: botões remapeados (controle conectado)", ControllerEmulationModel.BadgeText(cfg, false, true));
        Assert.Equal("Controle configurado: botões remapeados (nenhum controle conectado)", ControllerEmulationModel.BadgeText(cfg, false, false));
        Assert.Null(ControllerEmulationModel.BadgeText(new GameProfile(), false, true)); // the LED never makes an unconfigured game show the badge
        Assert.Contains("curva suave", ControllerEmulationModel.BadgeText(new GameProfile { ResponseCurve = "suave" }, false));
        Assert.Contains("zona morta 12%", ControllerEmulationModel.BadgeText(new GameProfile { ControllerDeadzone = 0.12 }, false));
    }
}
