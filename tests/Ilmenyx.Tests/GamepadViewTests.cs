// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GamepadViewTests
{
    private static GamepadState State(double lx = 0, double ly = 0, double? rt = null, params string[] buttons) =>
        new(lx, ly, 0, 0, 0, rt, 0, 0, new HashSet<string>(buttons));

    [Fact]
    public void LitCoversButtonsTriggersAndSticks()
    {
        var lit = GamepadView.Lit(State(0.7, -0.3, 0.8, "South"));
        Assert.Contains("South", lit); Assert.Contains("R2", lit); Assert.Contains("LeftStick", lit);
        Assert.DoesNotContain("L2", lit); Assert.DoesNotContain("RightStick", lit);
        Assert.Empty(GamepadView.Lit(State(0.05, 0.05, 0.02)));
    }

    [Fact]
    public void TriggerFallsBackToButtonWhenNoAnalogAxis()
    {
        var s = new GamepadState(0, 0, 0, 0, null, null, 0, 0, new HashSet<string> { "L2" });
        Assert.Equal(1, GamepadView.Trigger(s, true)); Assert.Equal(0, GamepadView.Trigger(s, false));
        Assert.Contains("L2", GamepadView.Lit(s));
    }

    [Fact]
    public void FaceLabelsFollowFamily()
    {
        Assert.Equal("A", GamepadView.FaceLabel(GamepadFamily.Xbox, GamepadButtons.South));
        Assert.Equal("B", GamepadView.FaceLabel(GamepadFamily.Nintendo, GamepadButtons.South));
        Assert.Equal("Y", GamepadView.FaceLabel(GamepadFamily.Generic, GamepadButtons.North));
    }

    [Fact]
    public void TrailKeepsOnlyTheLastSamples()
    {
        var t = new TrailBuffer(3);
        for (int i = 0; i < 5; i++) t.Add(i, 0);
        Assert.Equal([2.0, 3.0, 4.0], t.Snapshot().Select(p => p.X));
        t.Clear(); Assert.Equal(0, t.Count);
    }

    [Fact]
    public void DriftTextMatchesVerdict()
    {
        Assert.Equal("Sem deriva", GamepadView.DriftText(DriftVerdict.None));
        Assert.StartsWith("Possível deriva", GamepadView.DriftText(DriftVerdict.Possible));
        Assert.StartsWith("Deriva:", GamepadView.DriftText(DriftVerdict.Drift));
    }
}
