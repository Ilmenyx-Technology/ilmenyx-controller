// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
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
    public void PadAction(PadNav a)
    {
        if (!showcase) return;
        switch (a)
        {
            case PadNav.Back: if (HubOpen) CloseHub(); return;
            case PadNav.SectionPrev: HubCycleSection(-1); return;
            case PadNav.SectionNext: HubCycleSection(1); return;
            case PadNav.Restore: if (HubOpen) _ = HubRestoreFocusedAsync(); return;
            case PadNav.Help: _ = PadHelpAsync(); return;
        }
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (focused is null || !this.IsVisualAncestorOf(focused) || !focused.IsEffectivelyVisible) { FocusDefault(); return; }
        if (a == PadNav.Activate) { Press(focused); return; }
        Move(a, focused);
    }

    private void FocusDefault()
    {
        if (HubOpen) { hubPlay.Focus(NavigationMethod.Directional); return; }
        var items = posters.Children.OfType<Button>().ToList();
        var own = current is { } g ? items.FirstOrDefault(b => b.Name == "LGame_" + SafeName(g.Key)) : null;
        (own ?? items.FirstOrDefault())?.Focus(NavigationMethod.Directional);
    }

    /// <summary>Ⓐ: the key the control itself answers to (Enter presses a button, a chip or a menu item and opens a list; Space switches a check box).</summary>
    private static void Press(Control c)
    {
        if (!c.IsEffectivelyEnabled) return;
        var key = c is CheckBox or ToggleSwitch ? Key.Space : Key.Enter;
        c.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        c.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
    }

    private void Move(PadNav a, Control focused)
    {
        var key = a switch { PadNav.Up => Key.Up, PadNav.Down => Key.Down, PadNav.Left => Key.Left, _ => Key.Right };
        var dir = a switch { PadNav.Up => NavigationDirection.Up, PadNav.Down => NavigationDirection.Down, PadNav.Left => NavigationDirection.Left, _ => NavigationDirection.Right };
        var items = posters.Children.OfType<Button>().ToList();
        if (focused is Button fb && items.Contains(fb))
        {
            int i = items.IndexOf(fb), perRow = Math.Max(1, ShowcaseLayout.Compute(Bounds.Width > 0 ? Bounds.Width : 1180).Columns);
            if (a == PadNav.Up && i < perRow) { (chips.Children.OfType<ToggleButton>().FirstOrDefault(c => c.IsChecked == true && c.IsVisible) ?? chips.Children.OfType<ToggleButton>().FirstOrDefault(c => c.IsVisible))?.Focus(NavigationMethod.Directional); return; }
            MovePosterFocus(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
            return;
        }
        if (a == PadNav.Down && focused is ToggleButton chip && chips.Children.Contains(chip) && items.Count > 0) { items[0].Focus(NavigationMethod.Directional); return; }
        if (focused is Slider && a is PadNav.Left or PadNav.Right) { focused.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); return; }
        TopLevel.GetTopLevel(this)?.FocusManager?.TryMoveFocus(dir);
    }

    private async Task PadHelpAsync()
    {
        if (owner() is not { } window) return;
        await new ConfirmDialog(L.T("Navegar com o controle"), L.T("Direcional ou analógico esquerdo: mover o foco.\nⒶ abre ou ativa.\nⒷ volta.\nLB e RB trocam a seção na página do jogo.\nⓎ restaura o ajuste em foco, depois de perguntar.\nⓍ mostra esta ajuda.\n\nSó vale com esta janela em foco e nenhum jogo aberto pelo Ilmenyx rodando. O Ilmenyx só lê o controle; no PlayStation, Ⓐ é ✕, Ⓑ é ○, Ⓧ é □ e Ⓨ é △."), L.T("Entendi"), L.T("Fechar")).ShowDialog<bool?>(window);
    }
}
