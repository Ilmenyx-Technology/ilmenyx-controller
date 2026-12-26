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
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key != Key.F11 || e.KeyModifiers != KeyModifiers.None) return; e.Handled = true; if (SofaOpen) ExitSofa(); else EnterSofa(); }, RoutingStrategies.Tunnel);
        Page.HubChanged += () => { if (sofa is { IsVisible: false } && !Page.HubOpen) ShowSofa(true); }; // Ⓑ or Esc on the game's page goes back to the couch
        return layers;
    }

    /// <summary>Opens the couch mode; with it already open only brings the window to the front.</summary>
    public void EnterSofa()
    {
        if (sofa is null)
        {
            beforeSofa = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            Select(DefaultTab); Page.CloseHub(restoreFocus: false);
            sofa = new SofaView(Page); sofaLife = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            sofa.SetPad(padFamily, padBattery);
            sofa.Exit += ExitSofa;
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
