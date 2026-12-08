// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;
using Ilmenyx.Core;
using Xunit;

namespace Ilmenyx.Tests;

public class KeyboardMouseTests
{
    private static GamepadState St(double lx = 0, double ly = 0, double rx = 0, double ry = 0, double? lt = null, double? rt = null, int dx = 0, int dy = 0, params string[] buttons) =>
        new(lx, ly, rx, ry, lt, rt, dx, dy, new HashSet<string>(buttons));

    private static KeyboardMouseConfig Cfg(string left = "", string right = "", string dpad = "", params (string, string)[] buttons) =>
        new(StickBinding.Parse(left), StickBinding.Parse(right), StickBinding.Parse(dpad), buttons.ToDictionary(b => b.Item1, b => b.Item2));

    private static HashSet<ushort> Keys(KeyboardMouseTranslator t, GamepadState s, HashSet<ushort>? cur = null)
    {
        cur ??= [];
        foreach (var e in t.Tick(s, 0.004)) if (e.Type == KbmEvent.Key) { if (e.Value == 1) cur.Add(e.Code); else cur.Remove(e.Code); }
        return cur;
    }

    private static ushort K(string n) => KbmKeys.Code(n);

    [Theory]
    [InlineData("wasd", "W", "A", "S", "D")]
    [InlineData("arrows", "Up", "Left", "Down", "Right")]
    [InlineData("keys:I,J,K,L", "I", "J", "K", "L")]
    public void EightDirections(string mode, string up, string left, string down, string right)
    {
        // Stick y: negative = up (evdev); every direction and every diagonal.
        var cases = new (double X, double Y, string[] Expect)[]
        {
            (0, -1, [up]), (0, 1, [down]), (-1, 0, [left]), (1, 0, [right]),
            (1, -1, [up, right]), (-1, -1, [up, left]), (1, 1, [down, right]), (-1, 1, [down, left]), (0, 0, []),
        };
        foreach (var (x, y, expect) in cases)
        {
            var t = new KeyboardMouseTranslator(Cfg(left: mode));
            Assert.Equal(expect.Select(K).OrderBy(c => c), Keys(t, St(x, y)).OrderBy(c => c));
        }
    }

    [Fact]
    public void UpRightIsWAndD() => Assert.Equal(new[] { K("W"), K("D") }.Order(), Keys(new(Cfg(left: "wasd")), St(0.9, -0.9)).Order());

    [Fact]
    public void RightOnlyIsD() => Assert.Equal([K("D")], Keys(new(Cfg(left: "wasd")), St(0.9, 0.1)));

    [Fact]
    public void HysteresisPressesAt50AndReleasesUnder35()
    {
        var t = new KeyboardMouseTranslator(Cfg(left: "wasd")); var cur = new HashSet<ushort>();
        Keys(t, St(0.45), cur); Assert.Empty(cur);          // under the press edge
        Keys(t, St(0.55), cur); Assert.Equal([K("D")], cur); // past it
        Keys(t, St(0.40), cur); Assert.Equal([K("D")], cur); // between the edges: stays down
        Keys(t, St(0.34), cur); Assert.Empty(cur);          // released
        Keys(t, St(0.45), cur); Assert.Empty(cur);          // and it needs 0.5 again
    }

    [Fact]
    public void AxesAreIndependent()
    {
        var t = new KeyboardMouseTranslator(Cfg(left: "wasd")); var cur = new HashSet<ushort>();
        Keys(t, St(0.9, -0.9), cur);
        Keys(t, St(0.9, -0.2), cur); // y dropped under 0.35: only W lets go
        Assert.Equal([K("D")], cur);
    }

    [Fact]
    public void DPadFromHatAndFromButtons()
    {
        Assert.Equal([K("Left")], Keys(new(Cfg(dpad: "arrows")), St(dx: -1)));
        Assert.Equal(new[] { K("Up"), K("Right") }.Order(), Keys(new(Cfg(dpad: "arrows")), St(buttons: [GamepadButtons.DPadUp, GamepadButtons.DPadRight])).Order());
    }

    [Fact]
    public void EveryButtonMapsToItsKeyAndLetsGo()
    {
        foreach (var b in KeyboardMouseConfig.MappableButtons)
        {
            var t = new KeyboardMouseTranslator(Cfg(buttons: (b, "F5")));
            var s = b is GamepadButtons.L2 or GamepadButtons.R2 ? St(lt: b == GamepadButtons.L2 ? 1 : 0, rt: b == GamepadButtons.R2 ? 1 : 0) : St(buttons: b);
            var down = t.Tick(s, 0.004); Assert.Contains(new KbmEvent(KbmEvent.Key, K("F5"), 1), down);
            Assert.Contains(new KbmEvent(KbmEvent.Key, K("F5"), 0), t.Tick(St(lt: 0, rt: 0), 0.004));
        }
    }

    [Fact]
    public void L3R3AndMouseButtons()
    {
        var t = new KeyboardMouseTranslator(Cfg(buttons: [(GamepadButtons.L3, "Shift"), (GamepadButtons.R3, KbmKeys.MouseMiddle), (GamepadButtons.South, KbmKeys.MouseLeft), (GamepadButtons.East, KbmKeys.MouseRight)]));
        Assert.Equal(new ushort[] { K("Shift"), 0x112 }.Order(), Keys(t, St(buttons: [GamepadButtons.L3, GamepadButtons.R3])).Order());
        Assert.Equal(new ushort[] { 0x110, 0x111 }.Order(), Keys(new(Cfg(buttons: [(GamepadButtons.South, KbmKeys.MouseLeft), (GamepadButtons.East, KbmKeys.MouseRight)])), St(buttons: [GamepadButtons.South, GamepadButtons.East])).Order());
    }

    [Fact]
    public void TriggerIsDigitalWithHysteresis()
    {
        var t = new KeyboardMouseTranslator(Cfg(buttons: (GamepadButtons.R2, KbmKeys.MouseLeft))); var cur = new HashSet<ushort>();
        Keys(t, St(rt: 0.4), cur); Assert.Empty(cur);
        Keys(t, St(rt: 0.6), cur); Assert.Single(cur);
        Keys(t, St(rt: 0.4), cur); Assert.Single(cur);
        Keys(t, St(rt: 0.3), cur); Assert.Empty(cur);
    }

    [Fact]
    public void ButtonAndStickOnTheSameKeyStayDownUntilBothLetGo()
    {
        var t = new KeyboardMouseTranslator(Cfg(left: "wasd", buttons: (GamepadButtons.South, "W"))); var cur = new HashSet<ushort>();
        Keys(t, St(0, -1, buttons: GamepadButtons.South), cur); Keys(t, St(0, 0, buttons: GamepadButtons.South), cur);
        Assert.Equal([K("W")], cur);
        Keys(t, St(), cur); Assert.Empty(cur);
    }

    [Fact]
    public void MouseSpeedIsZeroInsideTheDeadzoneAndMonotonic()
    {
        Assert.Equal(0, KeyboardMouseTranslator.Speed(KeyboardMouseTranslator.MouseDeadzone, 5));
        Assert.Equal(0, KeyboardMouseTranslator.Speed(0.1, 10));
        double prev = 0;
        for (double d = 0.16; d <= 1.0001; d += 0.02) { double v = KeyboardMouseTranslator.Speed(d, 5); Assert.True(v > prev); prev = v; }
        for (int s = 1; s < 10; s++) Assert.True(KeyboardMouseTranslator.Speed(0.8, s + 1) > KeyboardMouseTranslator.Speed(0.8, s));
        Assert.Equal(KeyboardMouseTranslator.MaxSpeed(5), KeyboardMouseTranslator.Speed(1, 5), 6);
    }

    [Fact]
    public void MouseMovesInTheStickDirectionOnEitherStickAndInvertsY()
    {
        int Sum(KeyboardMouseTranslator t, GamepadState s, ushort code) { int n = 0; for (int i = 0; i < 250; i++) foreach (var e in t.Tick(s, 0.004)) if (e.Type == KbmEvent.Rel && e.Code == code) n += e.Value; return n; }
        // 1 second at full right-down deflection: about MaxSpeed(5) * 1/sqrt2 per axis
        var right = new KeyboardMouseTranslator(Cfg(right: "mouse:5"));
        int x = Sum(right, St(rx: 0.707, ry: 0.707), KbmEvent.RelX); Assert.InRange(x, 1, 10_000); Assert.True(x > 0);
        var y = Sum(new(Cfg(left: "mouse:5")), St(0, 1), KbmEvent.RelY); Assert.InRange(y, 0.95 * KeyboardMouseTranslator.MaxSpeed(5), 1.05 * KeyboardMouseTranslator.MaxSpeed(5));
        Assert.True(Sum(new(Cfg(left: "mouse:5:inv")), St(0, 1), KbmEvent.RelY) < 0);
        Assert.Equal(0, Sum(new(Cfg(left: "mouse:5")), St(0.1, 0.1), KbmEvent.RelX)); // dead zone
        Assert.True(Sum(new(Cfg(right: "mouse:5")), St(-1, 0, 0, 0), KbmEvent.RelX) == 0); // the other stick does nothing
    }

    [Fact]
    public void FractionsCarryOverBetweenTicks()
    {
        var t = new KeyboardMouseTranslator(Cfg(left: "mouse:1")); int n = 0;
        for (int i = 0; i < 1000; i++) foreach (var e in t.Tick(St(1, 0), 0.001)) if (e.Code == KbmEvent.RelX) n += e.Value;
        Assert.InRange(n, 249, 250); // 250 px/s for 1 s, even with 0.25 px per tick
    }

    [Fact]
    public void WheelEmitsStepsByRateUpIsPositive()
    {
        var t = new KeyboardMouseTranslator(Cfg(right: "wheel")); int up = 0, down = 0;
        for (int i = 0; i < 250; i++) { foreach (var e in t.Tick(St(ry: -1), 0.004)) if (e.Code == KbmEvent.RelWheel) up += e.Value; }
        var t2 = new KeyboardMouseTranslator(Cfg(right: "wheel"));
        for (int i = 0; i < 250; i++) { foreach (var e in t2.Tick(St(ry: 1), 0.004)) if (e.Code == KbmEvent.RelWheel) down += e.Value; }
        Assert.InRange(up, 11, 12); Assert.InRange(down, -12, -11);
        Assert.Empty(new KeyboardMouseTranslator(Cfg(right: "wheel")).Tick(St(ry: 0.1), 0.004));
    }

    [Fact]
    public void NoneModeDoesNothing() => Assert.Empty(new KeyboardMouseTranslator(KeyboardMouseConfig.Blank).Tick(St(1, 1, 1, 1, 1, 1, 1, 1, GamepadButtons.South), 0.004));

    [Fact]
    public void PresetsHaveTheirContent()
    {
        var fps = KeyboardMouseConfig.Preset(KeyboardMouseConfig.FirstPerson);
        Assert.Equal(StickMode.Wasd, fps.Left.Mode); Assert.Equal(StickMode.Mouse, fps.Right.Mode); Assert.Equal(KbmKeys.MouseLeft, fps.Buttons[GamepadButtons.R2]); Assert.Equal(KbmKeys.MouseRight, fps.Buttons[GamepadButtons.L2]);
        var pl = KeyboardMouseConfig.Preset(KeyboardMouseConfig.Platform);
        Assert.Equal(StickMode.Arrows, pl.Left.Mode); Assert.Equal(StickMode.Arrows, pl.DPad.Mode); Assert.Equal("Space", pl.Buttons[GamepadButtons.South]);
        var st = KeyboardMouseConfig.Preset(KeyboardMouseConfig.Strategy);
        Assert.Equal(StickMode.Mouse, st.Left.Mode); Assert.Equal(StickMode.Wheel, st.Right.Mode);
        Assert.Empty(KeyboardMouseConfig.Preset(KeyboardMouseConfig.BlankPreset).ToMap());
        foreach (var (id, _) in KeyboardMouseConfig.Presets) foreach (var k in KeyboardMouseConfig.Preset(id).Buttons.Values) Assert.True(KbmKeys.IsKey(k));
    }

    [Fact]
    public void ConfigRoundtripsThroughTheMapAndTheProfileJson()
    {
        var c = new KeyboardMouseConfig(StickBinding.Parse("keys:I,J,K,L"), StickBinding.Parse("mouse:7:inv"), StickBinding.Parse("wheel"), new Dictionary<string, string> { [GamepadButtons.South] = "Space", [GamepadButtons.L3] = KbmKeys.MouseMiddle });
        var p = new GameProfile { KeyboardMouseOn = true, KeyboardMouseMap = c.ToMap() };
        var back = JsonSerializer.Deserialize<GameProfile>(JsonSerializer.Serialize(p))!;
        Assert.True(back.KeyboardMouseOn);
        Assert.Equal(c.ToMap().OrderBy(x => x.Key), KeyboardMouseConfig.Parse(back.KeyboardMouseMap).ToMap().OrderBy(x => x.Key));
        var r = KeyboardMouseConfig.Parse(back.KeyboardMouseMap);
        Assert.Equal(7, r.Right.Sensitivity); Assert.True(r.Right.InvertY); Assert.Equal(["I", "J", "K", "L"], r.Left.Keys);
    }

    [Fact]
    public void OldProfileJsonHasNoKeyboardMouse()
    {
        var p = JsonSerializer.Deserialize<GameProfile>("{\"EmulateAs\":\"xbox360\"}")!;
        Assert.False(p.KeyboardMouseOn); Assert.Null(p.KeyboardMouseMap);
        Assert.Equal(StickMode.None, KeyboardMouseConfig.Parse(p.KeyboardMouseMap).Left.Mode);
    }

    [Theory]
    [InlineData("bogus")] [InlineData("keys:A,B,C")] [InlineData("keys:A,B,C,Nope")] [InlineData("mouse:x")] [InlineData("")]
    public void InvalidBindingTextIsOff(string s) => Assert.Equal(StickMode.None, StickBinding.Parse(s).Mode);

    [Fact]
    public void SensitivityIsClampedAndUnknownKeysDropped()
    {
        Assert.Equal(10, StickBinding.Parse("mouse:99").Sensitivity); Assert.Equal(1, StickBinding.Parse("mouse:0").Sensitivity);
        var c = KeyboardMouseConfig.Parse(new Dictionary<string, string> { [GamepadButtons.South] = "Nope", [GamepadButtons.East] = "B", ["Zzz"] = "A" });
        Assert.Equal(["East"], c.Buttons.Keys);
    }

    [Fact]
    public void KeyTableCodesAreUniqueAndKnownOnes()
    {
        Assert.Equal(KbmKeys.Names.Count, KbmKeys.AllCodes.Count);
        Assert.Equal(17, K("W")); Assert.Equal(30, K("A")); Assert.Equal(31, K("S")); Assert.Equal(32, K("D")); Assert.Equal(57, K("Space")); Assert.Equal(103, K("Up")); Assert.Equal(2, K("1")); Assert.Equal(11, K("0")); Assert.Equal(0x110, K(KbmKeys.MouseLeft));
    }
}

public class StickClickViewTests
{
    [Fact]
    public void ClickAndMovementAreSeparateLitParts()
    {
        var click = GamepadView.Lit(new GamepadState(0, 0, 0, 0, 0, 0, 0, 0, new HashSet<string> { GamepadButtons.L3 }));
        Assert.Contains(GamepadButtons.L3, click); Assert.DoesNotContain("LeftStick", click); // click alone: no movement
        var move = GamepadView.Lit(new GamepadState(0.8, 0, 0, 0.9, 0, 0, 0, 0, new HashSet<string>()));
        Assert.Contains("LeftStick", move); Assert.Contains("RightStick", move); Assert.DoesNotContain(GamepadButtons.L3, move);
        var both = GamepadView.Lit(new GamepadState(0.8, 0, 0, 0, 0, 0, 0, 0, new HashSet<string> { GamepadButtons.L3, GamepadButtons.R3 }));
        Assert.Contains(GamepadButtons.L3, both); Assert.Contains(GamepadButtons.R3, both); Assert.Contains("LeftStick", both); Assert.DoesNotContain("RightStick", both);
    }
}
