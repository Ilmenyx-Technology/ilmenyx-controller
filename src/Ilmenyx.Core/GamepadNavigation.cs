// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>What a pad press means inside the games window (menu navigation, not game input).</summary>
public enum PadNav { Up, Down, Left, Right, Activate, Back, SectionPrev, SectionNext, Restore, Help }

/// <summary>
/// Pure mapping from a pad's state to navigation actions, one instance per pad. D-pad and the left stick move (the stick past a dead zone, one axis at a time;
/// holding repeats after <see cref="InitialDelayMs"/> every <see cref="RepeatMs"/>); South activates, East goes back, North restores, West opens the help,
/// L1/R1 switch section. Buttons act on the press only, so a button already held when the pad was first read never fires. While Guide is held nothing fires
/// (Guide+Start and the Guide hold are the Ilmenyx hotkeys). Feed it every report and call <see cref="Tick"/> now and then so a held direction keeps repeating.
/// </summary>
public sealed class GamepadNavigator(long initialDelayMs = 420, long repeatMs = 120, double deadzone = 0.55, double release = 0.35)
{
    public long InitialDelayMs { get; } = initialDelayMs;
    public long RepeatMs { get; } = repeatMs;
    private readonly HashSet<string> held = [];
    private bool first = true;
    private PadNav? dir; private long nextAt;
    private GamepadState last = GamepadState.Empty;

    private static readonly (string Button, PadNav Action)[] Buttons =
    [
        (GamepadButtons.South, PadNav.Activate), (GamepadButtons.East, PadNav.Back), (GamepadButtons.North, PadNav.Restore),
        (GamepadButtons.West, PadNav.Help), (GamepadButtons.L1, PadNav.SectionPrev), (GamepadButtons.R1, PadNav.SectionNext),
    ];

    /// <summary>A report arrived at <paramref name="nowMs"/>.</summary>
    public IReadOnlyList<PadNav> Feed(GamepadState s, long nowMs)
    {
        var o = new List<PadNav>();
        bool guide = s.Buttons.Contains(GamepadButtons.Guide);
        if (!first && !guide)
            foreach (var (b, a) in Buttons) if (s.Buttons.Contains(b) && !held.Contains(b)) o.Add(a);
        held.Clear(); foreach (var b in s.Buttons) held.Add(b);
        first = false; last = s;
        var now = guide ? null : Direction(s);
        if (now != dir) { dir = now; nextAt = nowMs + InitialDelayMs; if (now is { } d) o.Add(d); }
        return o;
    }

    /// <summary>Time passed with no new report: a held direction repeats.</summary>
    public IReadOnlyList<PadNav> Tick(long nowMs)
    {
        if (dir is not { } d || nowMs < nextAt) return [];
        nextAt = Math.Max(nextAt + RepeatMs, nowMs - RepeatMs / 2 + 1); // no burst after a long pause
        return [d];
    }

    /// <summary>Forgets everything (the pad went away or navigation was off): the next report is a fresh baseline.</summary>
    public void Reset() { held.Clear(); first = true; dir = null; last = GamepadState.Empty; }

    private PadNav? Direction(GamepadState s)
    {
        int dx = s.DPadX ?? 0, dy = s.DPadY ?? 0;
        if (s.Buttons.Contains(GamepadButtons.DPadLeft)) dx = -1; if (s.Buttons.Contains(GamepadButtons.DPadRight)) dx = 1;
        if (s.Buttons.Contains(GamepadButtons.DPadUp)) dy = -1; if (s.Buttons.Contains(GamepadButtons.DPadDown)) dy = 1;
        if (dx != 0 || dy != 0) return Math.Abs(dx) >= Math.Abs(dy) && dx != 0 ? (dx < 0 ? PadNav.Left : PadNav.Right) : (dy < 0 ? PadNav.Up : PadNav.Down);
        double x = s.LeftX ?? 0, y = s.LeftY ?? 0, ax = Math.Abs(x), ay = Math.Abs(y), max = Math.Max(ax, ay);
        // Hysteresis: it engages past the dead zone and lets go only below the (lower) release level, so a stick resting at the edge does not flutter.
        if (max < (dir is null ? deadzone : release)) return null;
        if (dir is PadNav.Left or PadNav.Right && ax >= ay * 0.8) return x < 0 ? PadNav.Left : PadNav.Right;
        if (dir is PadNav.Up or PadNav.Down && ay >= ax * 0.8) return y < 0 ? PadNav.Up : PadNav.Down;
        return ax >= ay ? (x < 0 ? PadNav.Left : PadNav.Right) : (y < 0 ? PadNav.Up : PadNav.Down);
    }
}

/// <summary>Where the pad focus sits in the games window: the top-bar tabs, the fixed hero, the library header and filter chips, the covers, the game's page, or elsewhere (other tabs).</summary>
public enum PadZone { Other, Tabs, Hero, Chips, Library, Covers, Hub }

/// <summary>What the window does for a pad action (the window only executes it).</summary>
public enum PadCommand { None, CycleTab, CycleHubSection, CloseHub, RestoreHub, Help, Press, SelectCover, FocusSelectedCover, FocusChips, FocusHero, FocusCovers, MovePoster, MoveGeneric }

public readonly record struct PadRoute(PadCommand Command, int Step = 0);

/// <summary>Pure routing of <see cref="PadNav"/> actions in the games window, so the rules (LB/RB tabs versus game-page sections, Ⓐ on a cover selects and goes to Jogar, Ⓑ from the hero goes back to the cover) are testable.</summary>
public static class PadRouter
{
    /// <param name="atEdge">Hero: nothing below inside the hero (last row). Covers: the first row of the grid.</param>
    public static PadRoute Route(PadNav a, PadZone zone, bool atEdge = false)
    {
        bool hub = zone == PadZone.Hub;
        switch (a)
        {
            case PadNav.SectionPrev: return new(hub ? PadCommand.CycleHubSection : PadCommand.CycleTab, -1);
            case PadNav.SectionNext: return new(hub ? PadCommand.CycleHubSection : PadCommand.CycleTab, 1);
            case PadNav.Back: return new(hub ? PadCommand.CloseHub : zone == PadZone.Hero ? PadCommand.FocusSelectedCover : PadCommand.None);
            case PadNav.Restore: return new(hub ? PadCommand.RestoreHub : PadCommand.None);
            case PadNav.Help: return new(PadCommand.Help);
            case PadNav.Activate: return new(zone == PadZone.Covers ? PadCommand.SelectCover : PadCommand.Press);
        }
        return zone switch
        {
            PadZone.Hero when a == PadNav.Down && atEdge => new(PadCommand.FocusChips),
            PadZone.Chips when a == PadNav.Up => new(PadCommand.FocusHero),
            PadZone.Chips when a == PadNav.Down => new(PadCommand.FocusCovers),
            PadZone.Library when a == PadNav.Up => new(PadCommand.FocusHero),
            PadZone.Covers when a == PadNav.Up && atEdge => new(PadCommand.FocusChips),
            PadZone.Covers => new(PadCommand.MovePoster),
            _ => new(PadCommand.MoveGeneric),
        };
    }

    /// <summary>Next tab index with wrap-around (RB on the last tab goes to the first).</summary>
    public static int CycleTab(int index, int count, int step) => count <= 0 ? 0 : ((index + step) % count + count) % count;

    /// <summary>Button names for the hint bar, in the family of the connected pad (Nintendo and unknown pads use the Xbox names: the code maps by position).</summary>
    public static (string Shoulders, string Select, string Back, string Help) Glyphs(GamepadFamily f) =>
        f == GamepadFamily.PlayStation ? ("L1/R1", "✕", "○", "□") : ("LB/RB", "Ⓐ", "Ⓑ", "Ⓧ");

    /// <summary>The top face button (<see cref="PadNav.Restore"/>), named like <see cref="Glyphs"/>.</summary>
    public static string TopGlyph(GamepadFamily f) => f == GamepadFamily.PlayStation ? "△" : "Ⓨ";
}
