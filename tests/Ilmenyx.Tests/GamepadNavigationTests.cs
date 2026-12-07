// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GamepadNavigationTests
{
    private static GamepadState S(double x = 0, double y = 0, int dx = 0, int dy = 0, params string[] buttons) =>
        new(x, y, 0, 0, 0, 0, dx, dy, new HashSet<string>(buttons));

    [Fact]
    public void Buttons_act_on_the_press_only_and_not_for_buttons_held_at_the_first_report()
    {
        var n = new GamepadNavigator();
        Assert.Empty(n.Feed(S(buttons: GamepadButtons.South), 0));                 // held when the pad was first read
        Assert.Empty(n.Feed(S(buttons: GamepadButtons.South), 10));               // still held
        Assert.Empty(n.Feed(S(), 20));
        Assert.Equal([PadNav.Activate], n.Feed(S(buttons: GamepadButtons.South), 30));
        Assert.Empty(n.Feed(S(buttons: GamepadButtons.South), 40));
        n.Feed(S(), 50);
        Assert.Equal([PadNav.Back], n.Feed(S(buttons: GamepadButtons.East), 60));
        n.Feed(S(), 70); Assert.Equal([PadNav.Restore], n.Feed(S(buttons: GamepadButtons.North), 80));
        n.Feed(S(), 90); Assert.Equal([PadNav.Help], n.Feed(S(buttons: GamepadButtons.West), 100));
        n.Feed(S(), 110); Assert.Equal([PadNav.SectionPrev], n.Feed(S(buttons: GamepadButtons.L1), 120));
        n.Feed(S(), 130); Assert.Equal([PadNav.SectionNext], n.Feed(S(buttons: GamepadButtons.R1), 140));
        n.Feed(S(), 150); Assert.Empty(n.Feed(S(buttons: GamepadButtons.Start), 160));
    }

    [Fact]
    public void Dpad_moves_once_then_repeats_after_the_delay()
    {
        var n = new GamepadNavigator(initialDelayMs: 400, repeatMs: 100);
        n.Feed(S(), 0);
        Assert.Equal([PadNav.Right], n.Feed(S(dx: 1), 1000));
        Assert.Empty(n.Tick(1200)); Assert.Empty(n.Tick(1399));
        Assert.Equal([PadNav.Right], n.Tick(1400));
        Assert.Empty(n.Tick(1450));
        Assert.Equal([PadNav.Right], n.Tick(1500));
        Assert.Empty(n.Feed(S(dx: 1), 1510));                                      // the same direction again is not a new press
        n.Feed(S(), 1520); Assert.Empty(n.Tick(2000));                               // released: no more repeats
        Assert.Equal([PadNav.Down], n.Feed(S(dy: 1), 2100));
        Assert.Equal([PadNav.Up], n.Feed(S(dy: -1), 2110));
    }

    [Fact]
    public void Stick_needs_to_leave_the_dead_zone_and_picks_the_dominant_axis()
    {
        var n = new GamepadNavigator(deadzone: 0.55, release: 0.35);
        n.Feed(S(), 0);
        Assert.Empty(n.Feed(S(x: 0.5), 10));                                        // inside the dead zone
        Assert.Equal([PadNav.Right], n.Feed(S(x: 0.8, y: 0.3), 20));
        Assert.Empty(n.Feed(S(x: 0.45), 30));                                       // hysteresis: still held below the dead zone, above the release level
        Assert.Empty(n.Feed(S(x: 0.3), 40)); Assert.Empty(n.Tick(5000));            // released
        Assert.Equal([PadNav.Up], n.Feed(S(x: 0.1, y: -0.9), 50));
        Assert.Equal([PadNav.Left], n.Feed(S(x: -0.9, y: 0.1), 60));
        Assert.Equal([PadNav.Down], n.Feed(S(buttons: GamepadButtons.DPadDown), 70)); // d-pad reported as buttons
        Assert.Empty(new GamepadNavigator().Feed(new GamepadState(null, null, null, null, null, null, null, null, new HashSet<string>()), 0)); // a pad with no axes
    }

    [Fact]
    public void Guide_silences_everything_so_the_Ilmenyx_hotkeys_keep_working()
    {
        var n = new GamepadNavigator();
        n.Feed(S(), 0);
        Assert.Empty(n.Feed(S(buttons: [GamepadButtons.Guide, GamepadButtons.Start]), 10));
        Assert.Empty(n.Feed(S(dx: 1, buttons: GamepadButtons.Guide), 20));
        Assert.Empty(n.Feed(S(buttons: [GamepadButtons.Guide, GamepadButtons.South]), 30));
        Assert.Empty(n.Tick(9000));
        n.Feed(S(), 40);
        Assert.Equal([PadNav.Activate], n.Feed(S(buttons: GamepadButtons.South), 50));
    }

    [Fact]
    public void Reset_makes_the_next_report_a_baseline_again()
    {
        var n = new GamepadNavigator();
        n.Feed(S(), 0); n.Reset();
        Assert.Empty(n.Feed(S(buttons: GamepadButtons.South), 10));
        Assert.Empty(n.Tick(100000));
    }

    [Fact]
    public void Shoulders_switch_tabs_outside_the_game_page_and_sections_inside_it()
    {
        Assert.Equal(new PadRoute(PadCommand.CycleTab, 1), PadRouter.Route(PadNav.SectionNext, PadZone.Covers));
        Assert.Equal(new PadRoute(PadCommand.CycleTab, -1), PadRouter.Route(PadNav.SectionPrev, PadZone.Other));
        Assert.Equal(new PadRoute(PadCommand.CycleHubSection, 1), PadRouter.Route(PadNav.SectionNext, PadZone.Hub));
        Assert.Equal(0, PadRouter.CycleTab(5, 6, 1)); Assert.Equal(5, PadRouter.CycleTab(0, 6, -1)); Assert.Equal(3, PadRouter.CycleTab(2, 6, 1));
        // The same codes the evdev layer reports for BTN_TL (0x136) and BTN_TR (0x137) reach the navigator as L1/R1 on Xbox and PlayStation pads alike.
        var n = new GamepadNavigator(); n.Feed(S(), 0);
        Assert.Equal([PadNav.SectionPrev], n.Feed(S(buttons: GamepadButtons.L1), 10)); n.Feed(S(), 20);
        Assert.Equal([PadNav.SectionNext], n.Feed(S(buttons: GamepadButtons.R1), 30));
    }

    [Theory]
    [InlineData(false)] // DualShock 4 (hid-playstation / hid-sony)
    [InlineData(true)]  // Xbox 360 (xpad)
    public void Evdev_BTN_TL_and_BTN_TR_reach_the_navigator_as_section_buttons(bool xpad)
    {
        var acc = new GamepadAccumulator(new Dictionary<int, AbsRange> { [0] = new(0, -32768, 32767, 128) }, xpadFace: xpad);
        var n = new GamepadNavigator(); n.Feed(acc.Snapshot(), 0);
        acc.Apply(new InputEvent(1, 0x136, 1)); Assert.Equal([PadNav.SectionPrev], n.Feed(acc.Snapshot(), 10));
        acc.Apply(new InputEvent(1, 0x136, 0)); n.Feed(acc.Snapshot(), 20);
        acc.Apply(new InputEvent(1, 0x137, 1)); Assert.Equal([PadNav.SectionNext], n.Feed(acc.Snapshot(), 30));
    }

    [Fact]
    public void A_on_a_cover_selects_it_and_B_from_the_hero_returns_to_the_cover()
    {
        Assert.Equal(PadCommand.SelectCover, PadRouter.Route(PadNav.Activate, PadZone.Covers).Command);
        Assert.Equal(PadCommand.Press, PadRouter.Route(PadNav.Activate, PadZone.Hero).Command);
        Assert.Equal(PadCommand.FocusSelectedCover, PadRouter.Route(PadNav.Back, PadZone.Hero).Command);
        Assert.Equal(PadCommand.CloseHub, PadRouter.Route(PadNav.Back, PadZone.Hub).Command);
        Assert.Equal(PadCommand.None, PadRouter.Route(PadNav.Back, PadZone.Covers).Command);
        Assert.Equal(PadCommand.None, PadRouter.Route(PadNav.Restore, PadZone.Covers).Command);
    }

    [Fact]
    public void Hero_and_library_hand_the_focus_to_each_other()
    {
        Assert.Equal(PadCommand.FocusChips, PadRouter.Route(PadNav.Down, PadZone.Hero, atEdge: true).Command);
        Assert.Equal(PadCommand.MoveGeneric, PadRouter.Route(PadNav.Down, PadZone.Hero, atEdge: false).Command);
        Assert.Equal(PadCommand.FocusHero, PadRouter.Route(PadNav.Up, PadZone.Chips).Command);
        Assert.Equal(PadCommand.FocusCovers, PadRouter.Route(PadNav.Down, PadZone.Chips).Command);
        Assert.Equal(PadCommand.FocusChips, PadRouter.Route(PadNav.Up, PadZone.Covers, atEdge: true).Command);
        Assert.Equal(PadCommand.MovePoster, PadRouter.Route(PadNav.Up, PadZone.Covers, atEdge: false).Command);
        Assert.Equal(PadCommand.MovePoster, PadRouter.Route(PadNav.Left, PadZone.Covers, atEdge: true).Command);
    }

    [Fact]
    public void Hint_glyphs_follow_the_pad_family()
    {
        Assert.Equal(("L1/R1", "✕", "○", "□"), PadRouter.Glyphs(GamepadFamily.PlayStation));
        Assert.Equal(("LB/RB", "Ⓐ", "Ⓑ", "Ⓧ"), PadRouter.Glyphs(GamepadFamily.Xbox));
        Assert.Equal(PadRouter.Glyphs(GamepadFamily.Xbox), PadRouter.Glyphs(GamepadFamily.Generic));
    }
}
