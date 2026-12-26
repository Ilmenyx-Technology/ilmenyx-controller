// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media.Transformation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>Pad side of the games window: routing of the pad actions (tabs versus the game's page), the family of the connected pad and the console-style hint bar.</summary>
public sealed partial class GamesWindow
{
    private readonly TextBlock padHints = new() { Name = "GamesPadHints", FontSize = 12, Foreground = Palette.Muted, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(24, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
    private GamepadFamily? padFamily;
    private Panel? tabsPanel;
    internal TextBlock PadHintBar => padHints;
    /// <summary>The hint bar text ("LB/RB Abas · Ⓐ Selecionar · …"), empty while no pad is connected.</summary>
    public string PadHintsText => padHints.IsVisible ? hintText : "";
    private string hintText = "";

    /// <summary>The family of the pad connected now (null: none); shows or hides the hint bar. Called on the UI thread.</summary>
    public void SetPadFamily(GamepadFamily? family) { if (padFamily == family) return; padFamily = family; RefreshPadHints(); sofa?.SetPad(padFamily, padBattery); pick?.SetPad(padFamily); }
    public GamepadFamily? PadFamily => padFamily;

    private void RefreshPadHints()
    {
        padHints.IsVisible = padFamily is not null;
        if (padFamily is not { } f) return;
        var g = PadRouter.Glyphs(f);
        bool hub = CurrentTab == "launcher" && Page.HubOpen;
        padHints.Inlines!.Clear();
        var items = new[] { (g.Shoulders, hub ? L.T("Seções") : L.T("Abas")), (g.Select, L.T("Selecionar")), (g.Back, L.T("Voltar")), (g.Help, L.T("Ajuda")) };
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) padHints.Inlines.Add(new Run("  ·  ") { Foreground = Palette.Faint });
            padHints.Inlines.Add(new Run(items[i].Item1) { FontWeight = FontWeight.SemiBold, Foreground = Palette.Fg });
            padHints.Inlines.Add(new Run(" " + items[i].Item2));
        }
        hintText = string.Concat(padHints.Inlines.OfType<Run>().Select(r => r.Text)); // plain text for the screen reader and the checks
        AutomationProperties.SetName(padHints, hintText);
    }

    private PadZone ZoneOf(Control? focused)
    {
        if (CurrentTab == "launcher" && Page.HubOpen) return PadZone.Hub;
        if (focused is not null && tabsPanel is not null && tabsPanel.IsVisualAncestorOf(focused)) return PadZone.Tabs;
        return CurrentTab == "launcher" ? Page.PadZoneOf(focused) : PadZone.Other;
    }

    /// <summary>One pad action: LB/RB switch the tab (the section inside the game's page), the rest goes to the library or to the focused control of the other pages.</summary>
    public void PadAction(PadNav a)
    {
        if (pick is not null) { pick.Act(a); return; }
        if (sofa is { IsVisible: true }) { sofa.Act(a); return; }
        var focused = FocusManager?.GetFocusedElement() as Control;
        bool usable = focused is not null && focused.IsEffectivelyVisible && this.IsVisualAncestorOf(focused);
        if (!usable && a is not (PadNav.SectionPrev or PadNav.SectionNext or PadNav.Help))
        {
            if (CurrentTab == "launcher") Page.PadFocusDefault(); else nav[CurrentTab].Focus(NavigationMethod.Directional);
            return;
        }
        var zone = ZoneOf(usable ? focused : null);
        var route = PadRouter.Route(a, zone, CurrentTab == "launcher" && Page.PadAtEdge(a, zone, focused));
        switch (route.Command)
        {
            case PadCommand.CycleTab: CycleTab(route.Step); return;
            case PadCommand.Help: _ = Page.PadHelpAsync(); return;
            case PadCommand.None: return;
        }
        if (CurrentTab == "launcher") Page.PadExecute(route, focused, a);
        else if (focused is not null) { if (route.Command == PadCommand.Press) LauncherPage.Press(focused); else LauncherPage.MoveFocus(a, focused); }
    }

    private void CycleTab(int step)
    {
        int i = Array.FindIndex(Tabs, t => t.Key == CurrentTab);
        string key = Tabs[PadRouter.CycleTab(i, Tabs.Length, step)].Key;
        Select(key); nav[key].Focus(NavigationMethod.Directional);
    }
}

/// <summary>The one focus look of the games window: a white ring with a dark gap (2 px + 2 px, as on the covers) that follows the control's corners, shown for keyboard and pad focus only, with a light scale on buttons.</summary>
internal static class FocusStyle
{
    public static IEnumerable<IStyle> Create()
    {
        var scale = new Setter(Visual.RenderTransformProperty, TransformOperations.Parse("scale(1.03)"));
        var moves = new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium } };
        return
        [
            new Style(x => x.Is<Control>()) { Setters = { new Setter(Control.FocusAdornerProperty, new FuncTemplate<Control>(() => new FocusRing())) } },
            new Style(x => x.OfType<Button>().Not(n => n.Class("cover")).Class(":focus-visible")) { Setters = { scale } },
            new Style(x => x.OfType<ToggleButton>().Class(":focus-visible")) { Setters = { scale } },
            // Fluent also paints its own thin focus border inside buttons: keep the button's own border instead, so the ring is the only mark.
            new Style(x => x.OfType<Button>().Class(":focus-visible").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) { Setters = { new Setter(ContentPresenter.BorderBrushProperty, new TemplateBinding(TemplatedControl.BorderBrushProperty)) } },
            new Style(x => x.OfType<ToggleButton>().Class(":focus-visible").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) { Setters = { new Setter(ContentPresenter.BorderBrushProperty, new TemplateBinding(TemplatedControl.BorderBrushProperty)) } },
            new Style(x => x.OfType<ToggleButton>()) { Setters = { new Setter(Animatable.TransitionsProperty, moves) } },
        ];
    }
}

/// <summary>The ring itself, drawn by Avalonia in the adorner layer around the focused control. The layer gives the adorner the control's exact size and a layout margin cannot grow it, so the ring is drawn outside those bounds: 2 px of gap, then 2 px of white.</summary>
internal sealed class FocusRing : Control
{
    private double radius = 4;
    public FocusRing()
    {
        IsHitTestVisible = false; Opacity = 0;
        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }];
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AdornerLayer.SetIsClipEnabled(this, false); // the ring lives outside the control's bounds
        radius = AdornerLayer.GetAdornedElement(this) is TemplatedControl t ? t.CornerRadius.TopLeft : 4;
        InvalidateVisual();
        Dispatcher.UIThread.Post(() => Opacity = 1, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext context)
    {
        double r = Math.Min(radius + 3, Math.Min(Bounds.Width, Bounds.Height) / 2 + 3);
        context.DrawRectangle(null, new Pen(Palette.Fg, 2), new Rect(-3, -3, Bounds.Width + 6, Bounds.Height + 6), r, r);
    }
}
