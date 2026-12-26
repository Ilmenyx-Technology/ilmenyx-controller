// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>Pad navigation of the games window: what each <see cref="PadNav"/> does on the library and on the game's page. The mapping from the pad is in <see cref="GamepadNavigator"/>.</summary>
public sealed partial class LauncherPage
{
    /// <summary>Raised when the game's page opens or closes (the window's hint bar names LB/RB "Seções" inside it, "Abas" outside).</summary>
    public event Action? HubChanged;
    private void RaiseHubChanged() => HubChanged?.Invoke();

    /// <summary>Where the focus sits, for <see cref="PadRouter"/>.</summary>
    public PadZone PadZoneOf(Control? focused)
    {
        if (!showcase || focused is null) return PadZone.Other;
        if (HubOpen) return PadZone.Hub;
        if (hero.IsVisualAncestorOf(focused)) return PadZone.Hero;
        if (posters.IsVisualAncestorOf(focused)) return PadZone.Covers;
        if (chips.IsVisualAncestorOf(focused)) return PadZone.Chips;
        return libraryBody.IsVisualAncestorOf(focused) ? PadZone.Library : PadZone.Other;
    }

    /// <summary>Hero: no button below the focused one inside the hero (its last row). Covers: the focused cover is in the first row.</summary>
    public bool PadAtEdge(PadNav a, PadZone zone, Control? focused)
    {
        if (focused is null) return false;
        if (zone == PadZone.Hero && a == PadNav.Down) return TopLevel.GetTopLevel(this)?.FocusManager?.FindNextElement(NavigationDirection.Down) is not Visual next || !hero.IsVisualAncestorOf(next);
        if (zone == PadZone.Covers && a == PadNav.Up) return focused is Button fb && posters.Children.IndexOf(fb) is var i && i >= 0 && i < Math.Max(1, ShowcaseLayout.Compute(Bounds.Width > 0 ? Bounds.Width : 1180).Columns);
        return false;
    }

    /// <summary>Executes a routed command that belongs to the library or the game's page.</summary>
    public void PadExecute(PadRoute r, Control? focused, PadNav a)
    {
        if (!showcase) return;
        switch (r.Command)
        {
            case PadCommand.CloseHub: CloseHub(); break;
            case PadCommand.CycleHubSection: HubCycleSection(r.Step); break;
            case PadCommand.RestoreHub: _ = HubRestoreFocusedAsync(); break;
            case PadCommand.Press: if (focused is not null) Press(focused); break;
            case PadCommand.SelectCover: if (focused is not null) { Press(focused); FocusHero(); } break; // Ⓐ on a cover only selects it; Jogar is one step away
            case PadCommand.FocusSelectedCover: if (current is { } g) FocusTile(g, directional: true); break;
            case PadCommand.FocusChips: (chips.Children.OfType<ToggleButton>().FirstOrDefault(c => c.IsChecked == true && c.IsVisible) ?? chips.Children.OfType<ToggleButton>().FirstOrDefault(c => c.IsVisible))?.Focus(NavigationMethod.Directional); break;
            case PadCommand.FocusHero: FocusHero(); break;
            case PadCommand.FocusCovers: FocusCover(); break;
            case PadCommand.MovePoster: MovePosterFocus(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = a switch { PadNav.Up => Key.Up, PadNav.Down => Key.Down, PadNav.Left => Key.Left, _ => Key.Right } }); break;
            case PadCommand.MoveGeneric when a is PadNav.Left or PadNav.Right && focused is ToggleButton chip && chips.Children.Contains(chip): // in order, across the lines the chips may wrap into
                var shown = chips.Children.Where(c => c.IsVisible).ToList(); int at = shown.IndexOf(chip) + (a == PadNav.Right ? 1 : -1);
                (at >= shown.Count ? pickButton : shown[Math.Max(0, at)]).Focus(NavigationMethod.Directional); break;
            case PadCommand.MoveGeneric: if (focused is not null) MoveFocus(a, focused); break;
        }
    }

    private void FocusHero() => (play.IsEffectivelyEnabled ? (Control)play : settingsBtn).Focus(NavigationMethod.Directional);

    private void FocusCover()
    {
        var items = posters.Children.OfType<Button>().ToList();
        var own = current is { } g ? items.FirstOrDefault(b => b.Name == "LGame_" + SafeName(g.Key)) : null;
        (own ?? items.FirstOrDefault())?.Focus(NavigationMethod.Directional);
    }

    /// <summary>The first action with nothing focused: the game's page goes to Jogar, the library to the selected cover.</summary>
    public void PadFocusDefault() { if (HubOpen) hubPlay.Focus(NavigationMethod.Directional); else FocusCover(); }

    /// <summary>Ⓐ: the key the control itself answers to (Enter presses a button, a chip or a menu item and opens a list; Space switches a check box).</summary>
    internal static void Press(Control c)
    {
        if (!c.IsEffectivelyEnabled) return;
        var key = c is CheckBox or ToggleSwitch ? Key.Space : Key.Enter;
        c.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        c.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
    }

    internal static void MoveFocus(PadNav a, Control focused)
    {
        var key = a switch { PadNav.Up => Key.Up, PadNav.Down => Key.Down, PadNav.Left => Key.Left, _ => Key.Right };
        var dir = a switch { PadNav.Up => NavigationDirection.Up, PadNav.Down => NavigationDirection.Down, PadNav.Left => NavigationDirection.Left, _ => NavigationDirection.Right };
        if (focused is Slider && a is PadNav.Left or PadNav.Right) { focused.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); return; }
        (TopLevel.GetTopLevel(focused)?.FocusManager?.FindNextElement(dir) as InputElement)?.Focus(NavigationMethod.Directional); // TryMoveFocus leaves the focus without its ring
    }

    internal async Task PadHelpAsync()
    {
        if (owner() is not { } window) return;
        await new ConfirmDialog(L.T("Navegar com o controle"), L.T("Direcional ou analógico esquerdo: mover o foco.\nⒶ ativa.\nⒷ volta.\nLB e RB trocam a aba (na página do jogo, a seção).\nⒶ numa capa a seleciona e leva o foco ao Jogar; Ⓑ no destaque volta à capa.\nⓎ restaura o ajuste em foco, depois de perguntar.\nⓍ mostra esta ajuda.\n\nSó vale com esta janela em foco e nenhum jogo aberto pelo Ilmenyx rodando. O Ilmenyx só lê o controle; no PlayStation, Ⓐ é ✕, Ⓑ é ○, Ⓧ é □ e Ⓨ é △."), L.T("Entendi"), L.T("Fechar")).ShowDialog<bool?>(window);
    }
}
