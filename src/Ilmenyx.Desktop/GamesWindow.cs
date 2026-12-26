// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>
/// Games-only window ("--games", game shortcuts with "--play KEY"): the JOGOS pages except the bottleneck detector (it needs the usage monitor). No monitor, sensors, tray icon or other pages
/// are created, so it opens fast and runs nothing in the background besides what the game being played needs.
/// </summary>
public sealed partial class GamesWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    public LauncherPage Page { get; }
    public const string DefaultTab = "launcher";
    private static readonly (string Key, Func<string> Label)[] Tabs = new (string Key, Func<string> Label)[]
    {
        ("launcher", () => L.T("Jogos")), ("achievements", () => L.T("Conquistas")), ("diary", () => L.T("Diário")), ("compat", () => L.T("Compatibilidade")),
        ("gamecheck", () => L.T("Jogo não abre?")), ("canrun", () => L.T("Meu PC roda isso?")), ("controllers", () => L.T("Controles")),
    }.Where(t => !(OperatingSystem.IsWindows() && t.Key is "gamecheck" or "compat")).ToArray(); // both are only about Proton and Linux ("Jogo não abre?" threw there), and LB/RB go through every tab
    private readonly Func<CancellationToken, AchievementsPage>? achievements; private readonly Func<CancellationToken, CanRunPage>? canRun; private readonly Func<CancellationToken, ControllersPage>? controllers;
    private readonly Dictionary<string, Button> nav = new();
    private readonly Dictionary<string, Control> pages = new();
    private readonly Panel host = new() { Name = "GamesHost" };
    private Control searchHost = null!;
    private DiaryPage? diary;
    public string CurrentTab { get; private set; } = "";
    /// <summary>The pad navigation of this window (null until it opens, and in automated runs without fixture pads).</summary>
    public GamesPadNavigation? PadNavigation { get; private set; }

    /// <summary>Maps a page key asked by a page (GameCheckPage links) to a tab of this window; null for pages that only exist in the full app.</summary>
    public static string? TabFor(string key) => Tabs.Any(t => t.Key == key) ? key : null;

    /// <param name="pageFactory">Builds the library page (default: the real one). Settable for UI fixtures, which never touch the real library or launch games.</param>
    /// <param name="achievements">Builds the Conquistas page (default: the real one). Settable for UI fixtures, which never read the real library or ask Steam.</param>
    /// <param name="padServices">The pads read for navigating this window (default: the real ones, except in automated runs with ILMENYX_NO_ONBOARDING=1). Settable so UI fixtures never open a device.</param>
    /// <param name="canRun">Builds the Meu PC roda isso? page (default: the real one). Settable for UI fixtures, which never touch the network or the real hardware.</param>
    public GamesWindow(Func<Func<Window?>, CancellationToken, LauncherPage>? pageFactory = null, Func<CancellationToken, AchievementsPage>? achievements = null, Func<CancellationToken, CanRunPage>? canRun = null, Func<CancellationToken, ControllersPage>? controllers = null, ControllersServices? padServices = null)
    {
        this.achievements = achievements; this.canRun = canRun; this.controllers = controllers;
        if (IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).ThemeLight) Palette.Apply(true);
        Icon = AppIcon.Window; Title = OperatingSystem.IsWindows() ? "Ilmenyx Controller" : L.T("Jogos — Ilmenyx Controller"); Width = 1180; Height = 780; MinWidth = 900; MinHeight = 560; Background = Palette.Bg;
        Page = pageFactory is null ? LauncherPage.Create(() => this, lifetime.Token, LauncherLayout.Showcase) : pageFactory(() => this, lifetime.Token);
        // Top bar: wordmark, one pill per page (the active one white), the clock and, on the Jogos page, the search field.
        var tabs = new WrapPanel { Name = "GamesNav", ItemSpacing = 6, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(tabs, L.T("JOGOS")); tabsPanel = tabs;
        foreach (var (key, label) in Tabs)
        {
            var b = new Button { Name = "GamesNav_" + key, Content = label(), FontSize = 13, FontWeight = FontWeight.Medium, Padding = new Thickness(13, 7), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderThickness = new Thickness(0) };
            AutomationProperties.SetName(b, label());
            string k = key; b.Click += (_, _) => Select(k);
            nav[key] = b; tabs.Children.Add(b);
        }
        Page.HubChanged += RefreshPadHints;
        tabs.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right) || TopLevel.GetTopLevel(tabs)?.FocusManager?.GetFocusedElement() is not Button f) return;
            var list = tabs.Children.OfType<Button>().ToList(); int i = list.IndexOf(f); if (i < 0) return;
            list[Math.Clamp(i + (e.Key == Key.Right ? 1 : -1), 0, list.Count - 1)].Focus(NavigationMethod.Directional); e.Handled = true;
        };
        // Lockup (MANUAL-ILMENYX §2, "sem endosso" inside the app): the approved symbol, "Ilmenyx" in Inter Bold with the serif "I" (cv08), a hairline and "Jogos" in regular, muted.
        var wordmark = new StackPanel { Name = "GamesWordmark", Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(wordmark, "Ilmenyx " + L.T("Jogos"));
        if (AppIcon.Symbol is { } symbol) wordmark.Children.Add(new Image { Name = "GamesSymbol", Source = symbol, Height = 24, VerticalAlignment = VerticalAlignment.Center });
        wordmark.Children.Add(new TextBlock { Name = "GamesProductName", Text = "Ilmenyx", FontSize = 17, FontWeight = FontWeight.Bold, FontFeatures = FontFeatureCollection.Parse("cv08"), VerticalAlignment = VerticalAlignment.Center });
        wordmark.Children.Add(new Border { Width = 1, Height = 16, Background = Palette.Line, VerticalAlignment = VerticalAlignment.Center });
        wordmark.Children.Add(new TextBlock { Name = "GamesSection", Text = L.T("Jogos"), FontSize = 15, FontWeight = FontWeight.Normal, Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center });
        searchHost = Page.SearchField; searchHost.Width = 200; searchHost.VerticalAlignment = VerticalAlignment.Center;
        // Clock (local time, HH:mm) before the search; refreshed at every minute change until the window closes. No network or battery indicators.
        var clock = new TextBlock { Name = "GamesClock", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Palette.Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(clock, L.T("Hora"));
        var sofaButton = UiKit.IconButton("BtnSofa", Icons.Tv, L.T("Modo sofá"), 32); sofaButton.Click += (_, _) => EnterSofa();
        ToolTip.SetTip(sofaButton, L.T("Modo sofá: tela cheia para usar com o controle (F11)"));
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = { sofaButton, clock } };
        var bar = new Grid { Name = "GamesTopBar", ColumnDefinitions = new("Auto,*,Auto,Auto"), RowDefinitions = new("Auto,Auto"), Margin = new Thickness(24, 10, 24, 10) };
        wordmark.Margin = new Thickness(0, 0, 16, 0); Grid.SetColumn(tabs, 1); Grid.SetColumn(right, 2); Grid.SetColumn(searchHost, 3);
        bar.Children.Add(wordmark); bar.Children.Add(tabs); bar.Children.Add(searchHost); bar.Children.Add(right);
        _ = RunClockAsync(clock, lifetime.Token);
        // Under ~1120 px the search drops to its own row instead of squeezing the pills.
        bar.SizeChanged += (_, e) =>
        {
            bool low = e.NewSize.Width < 1120;
            Grid.SetRow(searchHost, low ? 1 : 0); Grid.SetColumn(searchHost, low ? 0 : 3); Grid.SetColumnSpan(searchHost, low ? 3 : 1);
            searchHost.HorizontalAlignment = low ? HorizontalAlignment.Left : HorizontalAlignment.Right; searchHost.Margin = low ? new Thickness(0, 10, 0, 0) : new Thickness(12, 0, 0, 0);
        };
        var top = new Border { Name = "GamesTop", Background = Brushes.Transparent, BorderBrush = Palette.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
        pages["launcher"] = Page;
        host.Children.Add(Page);
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto") };
        // The Bug button has a reserved strip at the bottom, so it never covers covers or the drawer.
        var bug = BugButton.Create(); Grid.SetColumn(bug, 1);
        var bugStrip = new Grid { Name = "GamesBugStrip", Height = 40, ColumnDefinitions = new("*,Auto"), Margin = new Thickness(0, 0, 14, 0), Children = { PadHintBar, bug } };
        Grid.SetRow(host, 1); Grid.SetRow(bugStrip, 2); grid.Children.Add(top); grid.Children.Add(host); grid.Children.Add(bugStrip);
        Content = WithSofa(grid, top);
        Styles.AddRange(FocusStyle.Create()); // one visible keyboard/pad focus ring for every focusable control of this window
        // Ambient background: dark tint of the selected game's art, eased in ~400 ms; the plain background without art (and in the light theme, which keeps its own surface).
        Transitions = [new Avalonia.Animation.BrushTransition { Property = BackgroundProperty, Duration = TimeSpan.FromMilliseconds(400), Easing = IlmenyxTheme.Premium }];
        Page.AmbientChanged += c => Background = c is { } t && !Palette.IsLight ? new SolidColorBrush(t) : Palette.Bg;
        Select(DefaultTab);
        LauncherPage.GuardClose(this, () => Page);
        ControllerBackground? controllerBackground = null; GamesPadNavigation? padNavigation = null;
        Opened += (_, _) =>
        {
            if (padNavigation is null && (padServices is not null || Environment.GetEnvironmentVariable("ILMENYX_NO_ONBOARDING") != "1")) { padNavigation = new GamesPadNavigation(padServices ?? ControllersServices.Real(), () => Page, this, lifetime.Token); PadNavigation = padNavigation; padNavigation.Start(); }
            if (Environment.GetEnvironmentVariable("ILMENYX_NO_ONBOARDING") == "1" || controllerBackground is not null) return;
            controllerBackground = new ControllerBackground(ControllersServices.Real(), () => Page, () => this, Bring, lifetime.Token) { GoSofa = EnterSofa }; controllerBackground.Start();
        };
        Closed += (_, _) => lifetime.Cancel(); // a game being followed stops being followed; its temporary changes are undone
    }

    private static async Task RunClockAsync(TextBlock clock, CancellationToken ct)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(L.Current); // pt-BR / en / es: same HH:mm, culture-correct digits
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var now = DateTime.Now; clock.Text = MinuteClock.Text(now, culture);
                await Task.Delay(MinuteClock.MillisecondsToNextMinute(now), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Shows a tab, creating its page on first use (like the full app). Unknown keys are ignored.</summary>
    public void Select(string key)
    {
        if (TabFor(key) is not { } tab) return;
        if (!pages.ContainsKey(tab)) { var page = Build(tab); pages[tab] = page; host.Children.Add(page); }
        foreach (var (k, p) in pages) p.IsVisible = k == tab;
        if (tab != "launcher") Page.CloseHub(restoreFocus: false); // the game page belongs to the Jogos page
        searchHost.IsVisible = tab == "launcher";
        foreach (var (k, b) in nav) PaintTab(b, k == tab);
        CurrentTab = tab; RefreshPadHints();
        if (tab == "diary") diary?.Refresh(); // another window may have written to it
    }

    /// <summary>Active pill: white (Fg) fill with OnFg text, like the console's focused tab; the others muted, with the hover tint. The template's own hover colours are pinned too.</summary>
    internal static void PaintTab(Button b, bool on)
    {
        IBrush bg = on ? Palette.Fg : Brushes.Transparent, fg = on ? Palette.OnFg : Palette.Muted, hoverBg = on ? Palette.Fg : Palette.Hover, hoverFg = on ? Palette.OnFg : Palette.Fg;
        b.Background = bg; b.Foreground = fg;
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[key] = hoverBg;
        foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) b.Resources[key] = hoverFg;
        b.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent; b.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
    }

    private Control Build(string key)
    {
        Control Scroll(string name, Control c) { c.Margin = new Thickness(0, 4, 8, 12); return new ScrollViewer { Name = name, Content = c, Margin = new Thickness(24, 12, 16, 0) }; }
        switch (key)
        {
            case "achievements": { var a = achievements?.Invoke(lifetime.Token) ?? AchievementsPage.Create(lifetime.Token); a.Margin = new Thickness(0, 4, 8, 12); return new Border { Padding = new Thickness(24, 12, 16, 0), Child = a }; }
            case "diary":
                diary = new DiaryPage(Page, () => this);
                diary.GameAsked += g => { Select(DefaultTab); if (Page.SofaCurrent?.Key != g.Key) Page.Select(g); Page.OpenHub(); };
                diary.PickAsked += () => OpenPick(PickFrom.Stopped);
                return Scroll("DiaryScroll", diary);
            case "compat": return Scroll("CompatScroll", new CompatPage(GamePages.CompatServicesNow(), () => this, lifetime.Token));
            case "gamecheck":
                return Scroll("GameCheckScroll", new GameCheckPage(OperatingSystem.IsLinux() ? new GameCheckServices(new GameLaunchProbe().CollectAsync, GameUserFixRunner.RunAsync) /* its links go to Otimiza/Driver NVIDIA, full-app pages: null hides them instead of dead buttons */ : throw new PlatformNotSupportedException(), () => this, lifetime.Token));
            case "controllers": return Scroll("ControllersScroll", controllers?.Invoke(lifetime.Token) ?? new ControllersPage(ControllersServices.Real(), lifetime.Token));
            default:
                // CPU model and RAM come straight from /proc (no usage monitor in this window); the GPU/disk facts use the same collectors as the shell.
                return Scroll("CanRunScroll", canRun?.Invoke(lifetime.Token) ?? new CanRunPage(CanRunServices.Real(() => GamePages.LocalPcNow(LinuxMemoryInfo.CpuModel(), LinuxMemoryInfo.TotalBytes()), GamePages.SteamLibraryNow, GamePages.SteamArtNow), lifetime.Token));
        }
    }

    /// <summary>Brings the window back for a second launch (it may be minimised behind the game).</summary>
    public void Bring() { if (WindowState == WindowState.Minimized) WindowState = SofaOpen ? WindowState.FullScreen : WindowState.Normal; Activate(); }
}
