// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;
using Ilmenyx.Core;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GamePanelTests
{
    [Fact]
    public void ItemsListsOnlyWhatExists()
    {
        Assert.Equal([PanelItem.Continue, PanelItem.Volume, PanelItem.Achievements, PanelItem.Controller, PanelItem.Sofa, PanelItem.CloseGame], GamePanel.Items(true, true, true, true));
        Assert.Equal([PanelItem.Continue, PanelItem.CloseGame], GamePanel.Items(false, false, false, false));
        Assert.Equal([PanelItem.Continue, PanelItem.Volume, PanelItem.Controller, PanelItem.CloseGame], GamePanel.Items(true, false, true, false));
    }

    [Fact]
    public void MoveSkipsInformationAndStopsAtTheEnds()
    {
        bool[] lines = [true, true, false, true];
        Assert.Equal(1, GamePanel.Move(lines, 0, 1)); Assert.Equal(3, GamePanel.Move(lines, 1, 1)); Assert.Equal(1, GamePanel.Move(lines, 3, -1));
        Assert.Equal(3, GamePanel.Move(lines, 3, 1)); Assert.Equal(0, GamePanel.Move(lines, 0, -1)); Assert.Equal(0, GamePanel.Move([true, false], 0, 1));
    }

    [Theory]
    [InlineData(60, 1, 65)]
    [InlineData(60, -1, 55)]
    [InlineData(63, 1, 65)]
    [InlineData(63, -1, 60)]
    [InlineData(100, 1, 100)]
    [InlineData(98, 1, 100)]
    [InlineData(3, -1, 0)]
    [InlineData(0, -1, 0)]
    public void VolumeMovesInFivesInsideTheLimits(int now, int step, int expected) => Assert.Equal(expected, GamePanel.StepVolume(now, step));

    [Fact]
    public void WhatWasHeldWhenThePanelOpenedNeverActs()
    {
        static GamepadState S(params string[] b) => GamepadState.Empty with { Buttons = b.ToHashSet() };
        Assert.True(GamePanel.Neutral(GamepadState.Empty)); Assert.True(GamePanel.Neutral(S(GamepadButtons.R1))); // a button the panel does not use may stay down
        Assert.False(GamePanel.Neutral(S(GamepadButtons.South))); Assert.False(GamePanel.Neutral(S(GamepadButtons.East))); Assert.False(GamePanel.Neutral(S(GamepadButtons.Guide)));
        Assert.False(GamePanel.Neutral(S(GamepadButtons.DPadDown))); Assert.False(GamePanel.Neutral(GamepadState.Empty with { DPadY = 1 })); Assert.False(GamePanel.Neutral(GamepadState.Empty with { LeftY = -0.9 }));
        Assert.True(GamePanel.Neutral(GamepadState.Empty with { LeftX = 0.1 })); // a stick that rests a little off
        // The first neutral report is the navigator's starting point: the next press counts.
        var nav = new GamepadNavigator(); Assert.Empty(nav.Feed(GamepadState.Empty, 0)); Assert.Equal([PadNav.Activate], nav.Feed(S(GamepadButtons.South), 50));
    }

    [Fact]
    public void HotkeyIsOnByDefaultOnlyOnWindowsAndNeverForWhoTurnedItOff()
    {
        Assert.Equal(HotkeyMode.GuideStart, HotkeyModes.Saved(null, windows: true)); Assert.Equal(HotkeyMode.Off, HotkeyModes.Saved(null, windows: false));
        Assert.Equal(HotkeyMode.Off, HotkeyModes.Saved("off", windows: true)); Assert.Equal(HotkeyMode.HoldGuide, HotkeyModes.Saved("hold-guide", windows: true));
        // The file: never chosen stays unset through a save, and a file from an older version keeps its "off".
        Assert.Null(JsonSerializer.Deserialize<IlmenyxSettings>(JsonSerializer.Serialize(new IlmenyxSettings()))!.ControllerHotkey);
        Assert.Equal("off", JsonSerializer.Deserialize<IlmenyxSettings>("{\"ControllerHotkey\":\"off\"}")!.ControllerHotkey);
    }

    [Fact]
    public void AgoReadsLikeAPerson()
    {
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        string Ago(double minutes) => GamePanel.Ago(now.AddMinutes(-minutes), now);
        Assert.Equal("agora há pouco", Ago(0.5)); Assert.Equal("agora há pouco", Ago(-5)); // a clock that was wrong
        Assert.Equal("há 1 minuto", Ago(1.5)); Assert.Equal("há 20 minutos", Ago(20)); Assert.Equal("há 1 hora", Ago(60)); Assert.Equal("há 1 hora", Ago(119));
        Assert.Equal("há 5 horas", Ago(300)); Assert.Equal("há 1 dia", Ago(60 * 24)); Assert.Equal("há 29 dias", Ago(60 * 24 * 29)); Assert.Equal("em 16/11/2026", Ago(60 * 24 * 40));
    }
}
