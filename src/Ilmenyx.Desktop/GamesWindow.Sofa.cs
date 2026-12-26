// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>Couch mode of the games window: a full-screen layer (<see cref="SofaView"/>) over everything, for a TV and a pad. It is the same window, so the library, the launch and its questions are the usual ones.</summary>
public sealed partial class GamesWindow
{
    private readonly Panel layers = new() { Name = "GamesLayers" };
    private readonly LayoutTransformControl shell = new() { Name = "GamesShell" };
    private Control shellTop = null!;
    private SofaView? sofa; private WindowState beforeSofa; private CancellationTokenSource? sofaLife;
    private GamepadBattery? padBattery;

    /// <summary>Whether the couch mode is on (also while it shows a game's page).</summary>
    public bool SofaOpen => sofa is not null;
    internal SofaView? Sofa => sofa;
    /// <summary>Fixture: receives the window state instead of the real window changing (and coming to the front).</summary>
    public Action<WindowState>? SofaWindowState { get; init; }

    private Control WithSofa(Control content, Control top)
    {
        shell.Child = content; shellTop = top; layers.Children.Add(shell);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; if (SofaOpen) ExitSofa(); else EnterSofa(); return; }
            // The focus can be lost while the window switches to full screen or comes back from another program: the layer on screen still gets the key.
            if (((Control?)pick ?? (sofa is { IsVisible: true } ? sofa : null)) is not { } layer || layer.IsKeyboardFocusWithin) return;
            e.Handled = true; layer.Focus();
            layer.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = e.Key, KeyModifiers = e.KeyModifiers, KeySymbol = e.KeySymbol, PhysicalKey = e.PhysicalKey });
        }, RoutingStrategies.Tunnel);
        Page.HubChanged += () => { if (sofa is { IsVisible: false } && pick is null && !Page.HubOpen) ShowSofa(true); }; // Ⓑ or Esc on the game's page goes back to the couch
        Page.PickAsked += () => OpenPick();
        return layers;
    }

    // ---- "O que jogar hoje?", over the couch mode or over the window ----
    private PickView? pick; private readonly GamePicker picker = new();
    internal PickView? Picking => pick;

    internal void OpenPick(PickFrom from = PickFrom.Any)
    {
        if (pick is not null) return;
        pick = new PickView(Page, picker, padFamily, from);
        pick.Closed += () => ClosePick();
        pick.Play += g => { Select(DefaultTab); ClosePick(g); _ = Page.SofaPlayAsync(g); };
        pick.Details += g => { Select(DefaultTab); ClosePick(g); if (Page.SofaCurrent?.Key != g.Key) Page.Select(g); if (sofa is not null) ShowSofa(false); Page.OpenHub(); };
        layers.Children.Add(pick); shell.IsVisible = false; if (sofa is not null) sofa.IsVisible = false;
        Dispatcher.UIThread.Post(() => pick?.Focus(), DispatcherPriority.Loaded);
    }

    /// <param name="chosen">The drawn game to stay on; null goes back to where the draw was opened.</param>
    private void ClosePick(LibGame? chosen = null)
    {
        if (pick is not { } closing) return;
        pick = null; layers.Children.Remove(closing);
        if (sofa is not null) { if (chosen is not null) sofa.Go(chosen); ShowSofa(true); return; }
        shell.IsVisible = true;
        Dispatcher.UIThread.Post(() => { if (Page.HubOpen) return; if (chosen is null) { if (CurrentTab == "diary") diary?.FocusPick(); else Page.FocusPick(); } else Page.PadFocusDefault(); }, DispatcherPriority.Loaded);
    }

    /// <summary>Opens the couch mode; with it already open only brings the window to the front.</summary>
    public void EnterSofa()
    {
        ClosePick();
        if (sofa is null)
        {
            beforeSofa = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            Select(DefaultTab); Page.CloseHub(restoreFocus: false);
            sofa = new SofaView(Page); sofaLife = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            sofa.SetPad(padFamily, padBattery);
            sofa.Exit += ExitSofa;
            sofa.Pick += () => OpenPick();
            sofa.Details += g => { if (Page.SofaCurrent?.Key != g.Key) Page.Select(g); ShowSofa(false); Page.OpenHub(); };
            _ = RunClockAsync(sofa.Clock, sofaLife.Token);
            layers.Children.Add(sofa); ShowSofa(true);
            SetWindowState(WindowState.FullScreen);
        }
        if (SofaWindowState is null && !IsActive) Bring();
    }

    /// <summary>Back to the window as it was, on the game chosen in the couch mode.</summary>
    public void ExitSofa()
    {
        ClosePick();
        if (sofa is not { } closing) return;
        sofa = null; sofaLife?.Cancel(); layers.Children.Remove(closing);
        shell.IsVisible = shellTop.IsVisible = true; shell.LayoutTransform = null;
        SetWindowState(beforeSofa);
        if (closing.Chosen is { } g && g.Key != Page.SofaCurrent?.Key) Page.Select(g);
        Dispatcher.UIThread.Post(Page.PadFocusDefault, DispatcherPriority.Loaded);
    }

    private void SetWindowState(WindowState s) { if (SofaWindowState is { } f) f(s); else WindowState = s; }

    /// <summary>The couch layer, or the game's page of the window under it: without the tabs, which belong to the window, and enlarged to be read from the couch.</summary>
    private void ShowSofa(bool layer)
    {
        sofa!.IsVisible = layer; shell.IsVisible = !layer; shellTop.IsVisible = false;
        double zoom = Math.Max(1, Math.Min(layers.Bounds.Height / 675, layers.Bounds.Width / 1000));
        shell.LayoutTransform = layer ? null : new ScaleTransform(zoom, zoom);
        if (layer) Dispatcher.UIThread.Post(() => sofa?.Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>Battery of the pad in use, null when it does not say.</summary>
    internal void SetPadBattery(GamepadBattery? battery) { padBattery = battery; sofa?.SetPad(padFamily, padBattery); }
}
