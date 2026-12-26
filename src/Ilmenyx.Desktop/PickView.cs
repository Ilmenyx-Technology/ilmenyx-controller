// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ilmenyx.Core;
using static Ilmenyx.Desktop.SofaView;

namespace Ilmenyx.Desktop;

/// <summary>
/// "O que jogar hoje?": one game drawn (<see cref="GamePicker"/>), its art, the reason and what to do with it. The same layer covers the couch mode and the normal window, so the pad,
/// the keyboard and the mouse work alike in both; like <see cref="SofaView"/> it keeps the focus and moves its own selection. Local data only, nothing is recorded.
/// </summary>
internal sealed class PickView : Border
{
    private readonly LauncherPage page; private readonly GamePicker picker;
    private readonly ScaleTransform scale = new();
    private readonly Panel stage = new() { ClipToBounds = true };
    private readonly FadeArt hero = new();
    private readonly TextBlock initials = Initials(), reason = Text("PickReason", 30, FontWeight.Medium, Palette.Fg), empty = Text("PickEmpty", 30, FontWeight.Normal, Palette.Muted);
    private readonly Panel titleBox = new() { Height = 260, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Side, 0, Side, 340), Transitions = [Fade()] };
    private readonly StackPanel options = Line("PickOptions", 14), buttons = Line("PickButtons", 28), hints = Line("PickHints", 40);
    private List<(PickFrom From, string Label, IReadOnlyList<PickFacts> Group)> groups = [];
    private PickFrom from = PickFrom.Any; private bool onOptions; private int button, generation;
    private GamepadFamily? pad;

    public event Action? Closed;
    public event Action<LibGame>? Play, Details;
    public LibGame? Game { get; private set; }
    // What the fixtures read.
    public string Reason => reason.Text ?? "";
    public PickFrom From => from;

    public PickView(LauncherPage page, GamePicker picker, GamepadFamily? pad, PickFrom from = PickFrom.Any)
    {
        this.from = from; this.page = page; this.picker = picker; this.pad = pad;
        Name = "PickView"; Focusable = true; FocusAdorner = null; Background = Palette.Bg; ClipToBounds = true;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite); // the drawn game is this control's name
        Child = new LayoutTransformControl { LayoutTransform = scale, Child = stage, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var title = new StackPanel { Name = "PickTitle", Orientation = Orientation.Horizontal, Spacing = 20, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Side, 52, Side, 0), Children = { UiKit.Icon(Icons.Dice, 40, Palette.Fg), Text(null, 38, FontWeight.Bold, Palette.Fg, L.T("O que jogar hoje?")) } };
        options.VerticalAlignment = VerticalAlignment.Top; options.Margin = new Thickness(Side, 134, Side, 0);
        reason.VerticalAlignment = VerticalAlignment.Bottom; reason.Margin = new Thickness(Side, 0, Side, 266);
        buttons.VerticalAlignment = VerticalAlignment.Bottom; buttons.Margin = new Thickness(Side, 0, Side, 148);
        hints.VerticalAlignment = VerticalAlignment.Bottom; hints.Margin = new Thickness(Side, 0, Side, 34);
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center; empty.MaxWidth = 900;
        empty.Text = page.SofaGames().Count == 0 ? page.SofaLibraryText : L.T("Não há jogo para sortear agora: os da biblioteca estão em Terminados ou já estão abertos.");
        stage.Children.AddRange([hero, initials, Shade(Ramp(true, (Bg(0xF2), 0), (Bg(0xC0), 0.34), (Bg(0), 0.72))), Shade(Ramp(false, (Bg(0xD8), 0), (Bg(0x30), 0.24), (Bg(0), 0.42), (Bg(0xF2), 1))), title, options, titleBox, reason, buttons, hints, empty]);
        SizeChanged += (_, e) => ScaleTo(e.NewSize, scale, stage);
        AttachedToVisualTree += (_, _) => { page.SofaStateChanged += Refresh; Read(); Draw(); };
        DetachedFromVisualTree += (_, _) => { page.SofaStateChanged -= Refresh; generation++; hero.Clear(); FreeTitle(titleBox); };
    }

    /// <summary>The groups that hold a game now. The chosen one may have emptied: back to any game.</summary>
    private void Read()
    {
        var all = page.PickFactsNow();
        groups = new (PickFrom From, string Label)[] { (PickFrom.Any, L.T("Qualquer jogo")), (PickFrom.Queue, L.T("Na fila")), (PickFrom.NeverPlayed, L.T("Nunca joguei")), (PickFrom.Stopped, L.T("Comecei e parei")) }
            .Select(o => (o.From, o.Label, Group: GamePicker.Group(all, o.From, DateTime.Now))).Where(o => o.Group.Count > 0).ToList();
        if (groups.All(o => o.From != from)) from = PickFrom.Any;
    }
    private IReadOnlyList<PickFacts> Group => groups.FirstOrDefault(o => o.From == from).Group ?? [];

    /// <summary>A game opened or closed elsewhere: another draw only when the one on screen is not available any more.</summary>
    private void Refresh() { Read(); if (Group.All(f => f.Game.Key != Game?.Key)) Draw(); else Show(); }

    private void Draw()
    {
        var facts = picker.Next(Group); Game = facts?.Game;
        reason.Text = facts is null ? "" : GamePicker.Reason(facts, from, DateTime.Now);
        AutomationProperties.SetName(this, L.T("O que jogar hoje?") + (Game is null ? " " + empty.Text : " " + Game.Name + ". " + reason.Text));
        Show(); _ = ArtAsync();

        async Task ArtAsync()
        {
            int gen = ++generation; var g = Game; titleBox.Opacity = 0;
            var (picture, logo) = await LoadArtAsync(page, g);
            if (gen != generation) { picture?.Dispose(); logo?.Dispose(); return; }
            hero.Show(picture); ShowTitle(titleBox, initials, g, picture is not null, logo);
        }
    }

    private List<(string Name, string Text, Action Do)> Buttons() => Game is null ? [] :
        [("PickPlay", L.T("Jogar"), () => { if (Game is { } g) Play?.Invoke(g); }), .. Group.Count > 1 ? [("PickAgain", L.T("Sortear outro"), Draw)] : Array.Empty<(string, string, Action)>(), ("PickDetails", L.T("Detalhes"), () => { if (Game is { } g) Details?.Invoke(g); })];

    private void Show()
    {
        empty.IsVisible = Game is null; onOptions &= groups.Count > 1;
        options.Children.Clear(); options.IsVisible = groups.Count > 1;
        foreach (var o in groups) options.Children.Add(Chip("PickFrom_" + o.From, o.Label, o.From == from, o.From == from && onOptions, () => Choose(o.From)));
        var list = Buttons(); button = Math.Clamp(button, 0, Math.Max(0, list.Count - 1));
        buttons.Children.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            int at = i; bool main = i == 0; var text = Text(null, 27, FontWeight.SemiBold, main ? Palette.OnFg : Palette.Fg, list[i].Text);
            var b = Pill(list[i].Name, main ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { UiKit.Icon(Icons.Play, 26, Palette.OnFg), text } } : text, main ? Palette.Fg : Palette.Hover, () => { button = at; onOptions = false; Press(); });
            AutomationProperties.SetName(b, list[i].Text); buttons.Children.Add(Ringed(b, !onOptions && i == button));
        }
        var keys = pad is { } f ? PadRouter.Glyphs(f) : ("", "Enter", "Esc", L.T("Espaço"));
        var h = new List<(string, string, PadNav)>();
        if (Game is not null)
        {
            h.AddRange([(keys.Item2, onOptions ? L.T("Selecionar") : list[button].Text, PadNav.Activate), (keys.Item4, L.T("Detalhes"), PadNav.Help)]);
            if (Group.Count > 1) h.Add((pad is { } t ? PadRouter.TopGlyph(t) : "F3", L.T("Sortear outro"), PadNav.Restore));
        }
        h.Add((keys.Item3, L.T("Voltar"), PadNav.Back));
        FillHints(hints, h, pad is null, Act);
    }

    private void Press() { var list = Buttons(); if (button < list.Count) list[button].Do(); }
    private void Choose(PickFrom f) { if (f == from) { Show(); return; } from = f; Draw(); }

    public void SetPad(GamepadFamily? family) { if (pad == family) return; pad = family; Show(); }

    public void Act(PadNav a)
    {
        switch (a)
        {
            case PadNav.Back: Closed?.Invoke(); return;
            case PadNav.Restore: if (Group.Count > 1) Draw(); return;
            case PadNav.Help: if (Game is { } g) Details?.Invoke(g); return;
            case PadNav.Up: onOptions = groups.Count > 1; break;
            case PadNav.Down: onOptions = false; break;
            case PadNav.Activate: if (!onOptions) { Press(); return; } onOptions = false; break;
            case PadNav.Left or PadNav.Right:
                int step = a == PadNav.Right ? 1 : -1;
                if (!onOptions) { button = Math.Clamp(button + step, 0, Math.Max(0, Buttons().Count - 1)); break; }
                int i = groups.FindIndex(o => o.From == from) + step; if (i >= 0 && i < groups.Count) Choose(groups[i].From);
                return;
            default: return;
        }
        Show();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers != KeyModifiers.None || KeyAction(e.Key) is not { } a) return;
        Act(a); e.Handled = true;
    }
}
