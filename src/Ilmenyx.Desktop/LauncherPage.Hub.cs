// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.VisualTree;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>
/// The game's page ("Hub do jogo") of the games-only window: hero, a column of sections on the left and, on the right, summary rows
/// (label, short help, current value) that open the real control in place. Every control is one the old settings drawer already had.
/// </summary>
public sealed partial class LauncherPage
{
    private sealed record HubParts(Border Measured, Control ExeActions, Control PerfNote, Control ModeW, Control ResW, Control HzW, Control StyleW, Control PresetW, Control UpW, Control QualityNote,
        Control ExtraPresets, Control Code, Control HelpNote, Control HelpAdd, Border CoverCard);

    /// <summary>One setting of the hub: a summary row whose editor is an existing control. <see cref="Changed"/> is "different from the default".</summary>
    private sealed class HubItem
    {
        public required string Id, Section, Label, Help;
        public required Func<string> Value;
        public required Control[] Editor;
        public Func<bool> Changed = () => false;
        public Action? Restore;
        public Func<bool>? Visible;
        public bool Advanced;
        public Border Row = null!; public Button Toggle = null!, RestoreButton = null!; public TextBlock ValueText = null!, Chevron = null!; public Border Dot = null!; public StackPanel Body = null!;
        public bool Open;
        /// <summary>Where Down goes from the open row, when the nearest control below it is not the first one.</summary>
        public Control? First;
    }

    private static readonly (string Key, Func<string> Label)[] AllHubSections =
        [("overview", () => L.T("Visão geral")), ("perf", () => L.T("Desempenho")), ("proton", () => L.T("Proton e Wine")), ("gfx", () => L.T("Gráficos")), ("controller", () => L.T("Controle")), ("helpers", () => L.T("Programas auxiliares")), ("manage", () => L.T("Gerenciar"))];

    private static readonly (string Key, Func<string> Label)[] HubSections = AllHubSections.Where(s => !(OperatingSystem.IsWindows() && s.Key == "proton")).ToArray(); // no Proton or Wine on Windows

    private readonly List<HubItem> hubItems = [];
    private readonly Dictionary<string, Button> hubNav = [];
    private readonly Dictionary<string, StackPanel> hubSectionPanels = [];
    private readonly Dictionary<string, Border> hubAdvancedBoxes = [];
    private readonly Dictionary<string, Button> hubAdvancedToggles = [];
    private Grid hubHost = null!;
    private Border hubHero = null!, hubArt = null!, hubBodyHost = null!, hubEngineNote = null!;
    private Border hubSteamNote = null!;
    private string? hubSteamNow; // the game's current Steam launch options, read when the page opens and after Aplicar (not on every change: localconfig.vdf can be large)
    private TextBlock hubEngineText = null!, hubTitle = null!, hubStatus = null!, hubSectionTitle = null!;
    private WrapPanel hubChips = null!;
    private Button hubPlay = null!, hubStop = null!, hubClose = null!, hubBack = null!;
    private ProgressBar hubProgress = null!;
    private StackPanel hubOverview = null!;
    private ColumnDefinition hubNavColumn = null!;
    private readonly StackPanel ovSessions = new() { Name = "LOvSessions", Spacing = 3, Margin = new Thickness(0, 10, 0, 0), IsVisible = false };
    private TextBlock? ovFps, ovFpsNote, ovTime, ovTimeNote, ovCtl, ovCtlNote;
    private StackPanel? ovDiff;
    private string hubSection = "overview";

    /// <summary>Whether the game's page is open.</summary>
    public bool HubOpen => showcase && hubHost is { IsVisible: true };
    /// <summary>Key of the section on screen ("overview", "perf", "proton", "gfx", "controller", "helpers", "manage").</summary>
    public string HubSection => hubSection;
    public static IReadOnlyList<string> HubSectionKeys => HubSections.Select(s => s.Key).ToList();

    private static string OnOff(bool on) => on ? L.T("Ligado") : L.T("Desligado");

    private static string SectionLabel(string key) => HubSections.First(s => s.Key == key).Label();

    private void BuildHub(HubParts h)
    {
        // ---- hero ----
        hubBack = new Button { Name = "BtnHubBack", Content = "‹ " + L.T("Biblioteca"), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left };
        GlassStyle(hubBack); hubBack.Padding = new Thickness(14, 6);
        AutomationProperties.SetName(hubBack, L.T("Voltar à biblioteca")); ToolTip.SetTip(hubBack, L.T("Voltar à biblioteca (Esc)"));
        hubBack.Click += (_, _) => CloseHub();
        hubTitle = new TextBlock { Name = "LHubTitle", FontSize = 32, FontWeight = FontWeight.Bold, Foreground = Palette.Fg, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        hubChips = new WrapPanel { Name = "LHubChips", ItemSpacing = 0, LineSpacing = 0 };
        hubStatus = new TextBlock { Name = "LHubStatus", Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        AutomationProperties.SetLiveSetting(hubStatus, AutomationLiveSetting.Polite);
        hubProgress = new ProgressBar { Name = "LHubProgress", IsIndeterminate = true, IsVisible = false, Height = 4, MinHeight = 4, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        void mirror() => hubStatus.Text = string.Join("\n", new[] { status.Text, emuStatus.IsVisible ? emuStatus.Text : null }.Where(x => !string.IsNullOrEmpty(x)));
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) mirror(); };
        emuStatus.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty || e.Property == Visual.IsVisibleProperty) mirror(); };
        hubPlay = new Button { Name = "BtnHubPlay", Content = L.T("Jogar"), FontSize = 15, FontWeight = FontWeight.SemiBold, Padding = new Thickness(34, 12), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), Background = Palette.Fg, Foreground = Palette.OnFg, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) hubPlay.Resources[key] = Palette.Fg;
        foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) hubPlay.Resources[key] = Palette.OnFg;
        foreach (var key in new[] { "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" }) hubPlay.Resources[key] = Brushes.Transparent;
        hubStop = new Button { Name = "BtnHubStopWatch", Content = L.T("Parar acompanhamento"), IsVisible = false, VerticalAlignment = VerticalAlignment.Bottom };
        hubClose = new Button { Name = "BtnHubCloseGame", Content = L.T("Fechar jogo"), IsVisible = false, VerticalAlignment = VerticalAlignment.Bottom };
        GlassStyle(hubStop); GlassStyle(hubClose); hubStop.VerticalAlignment = hubClose.VerticalAlignment = VerticalAlignment.Bottom;
        hubPlay.Click += async (_, _) => await PlayAsync();
        hubStop.Click += async (_, _) => await StopWatchingAsync();
        hubClose.Click += async (_, _) => await CloseGameAsync();
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Spacing = 8, Children = { hubBack, hubTitle, hubChips, hubProgress, hubStatus } };
        var right = new WrapPanel { ItemSpacing = 10, LineSpacing = 10, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0), Children = { hubStop, hubClose, hubPlay } };
        Grid.SetColumn(right, 1);
        hubArt = new Border { IsHitTestVisible = false };
        var scrimH = new Border { IsHitTestVisible = false, Background = HeroScrim.Horizontal() }; var scrimV = new Border { IsHitTestVisible = false, Background = HeroScrim.Vertical() };
        var content = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new Thickness(32, 20, 32, 22), Children = { left, right } };
        hubHero = new Border
        {
            Name = "LHubHero", MinHeight = 200, CornerRadius = new CornerRadius(IlmenyxTheme.ContainerRadius), ClipToBounds = true, Background = Palette.Card, BoxShadow = IlmenyxTheme.SoftShadow, Margin = new Thickness(24, 16, 24, 8),
            Child = new Grid { ClipToBounds = true, Children = { hubArt, scrimH, scrimV, content } },
        };
        hubHero.ActualThemeVariantChanged += (_, _) => { scrimH.Background = HeroScrim.Horizontal(); scrimV.Background = HeroScrim.Vertical(); hubHero.BoxShadow = IlmenyxTheme.SoftShadow; };
        AutomationProperties.SetName(hubHero, L.T("Jogo selecionado"));

        // ---- sections column ----
        var nav = new StackPanel { Name = "LHubNav", Spacing = 4 };
        AutomationProperties.SetName(nav, L.T("Seções do jogo"));
        KeyboardNavigation.SetTabNavigation(nav, KeyboardNavigationMode.Once);
        foreach (var (key, _) in HubSections)
        {
            var dot = new Border { Name = "LHubDot_" + key, Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            var b = new Button
            {
                Name = "LHubNav_" + key, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 11), FontSize = 14, FontWeight = FontWeight.Medium,
                CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { dot, new TextBlock { Text = SectionLabel(key), VerticalAlignment = VerticalAlignment.Center } } },
            };
            AutomationProperties.SetName(b, SectionLabel(key)); b.Tag = dot;
            string k = key; b.Click += (_, _) => ShowSection(k);
            hubNav[key] = b; nav.Children.Add(b);
        }
        nav.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || TopLevel.GetTopLevel(nav)?.FocusManager?.GetFocusedElement() is not Button f) return;
            var list = nav.Children.OfType<Button>().ToList(); int i = list.IndexOf(f); if (i < 0) return;
            list[Math.Clamp(i + (e.Key == Key.Down ? 1 : -1), 0, list.Count - 1)].Focus(NavigationMethod.Directional); e.Handled = true;
        };
        var hints = new TextBlock { Name = "LHubHints", Text = L.T("LB/RB troca a seção\nⒶ abre · Ⓑ volta\nⓎ restaura · Ⓧ ajuda"), FontSize = 11, Foreground = Palette.Faint, LineHeight = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 14, 6, 0) };
        var navColumn = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(hints, Dock.Bottom); navColumn.Children.Add(hints); navColumn.Children.Add(nav);
        var navBorder = new Border { Padding = new Thickness(16, 12), BorderBrush = Palette.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = navColumn };

        // ---- section contents ----
        hubEngineText = new TextBlock { Name = "LHubEngineNote", FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Fg };
        hubEngineNote = new Border { Background = Palette.AccentContainer, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 0, 12), IsVisible = false, Child = hubEngineText };
        BuildHubItems(h);
        BuildHubOverview();
        foreach (var (key, _) in HubSections.Where(s => s.Key != "overview")) hubSectionPanels[key] = BuildHubSection(key, h);
        hubSectionPanels["overview"] = hubOverview;

        hubSectionTitle = new TextBlock { Name = "LHubSectionTitle", FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 14) };
        hubBodyHost = new Border { Name = "LHubSectionHost", Child = hubOverview };
        // Steam games only get their settings through Steam's launch options: say so loudly while what Steam has differs from what the page shows.
        var steamApplyNow = UiKit.Primary("BtnHubSteamApply", L.T("Aplicar na Steam")); steamApplyNow.VerticalAlignment = VerticalAlignment.Center;
        steamApplyNow.Click += async (_, _) => { await ApplySteamAsync(steamApplyNow); RefreshHub(); };
        var steamNoteText = new TextBlock { Text = OperatingSystem.IsWindows() ? L.T("Estes ajustes ainda não valem: nos jogos da Steam eles só entram depois de aplicados nas opções de inicialização da Steam. A Steam precisa ser fechada nessa hora.")
            : L.T("Estes ajustes ainda não valem: nos jogos da Steam eles só entram depois de aplicados nas opções de inicialização da Steam (inclusive a medição de FPS). A Steam precisa ser fechada nessa hora."), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var steamNoteGrid = new Grid { ColumnDefinitions = new("*,Auto"), Children = { steamNoteText, steamApplyNow } };
        Grid.SetColumn(steamApplyNow, 1);
        hubSteamNote = new Border { Name = "LHubSteamNote", Background = Palette.AccentContainer, BorderBrush = Palette.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 0, 14), IsVisible = false, Child = steamNoteGrid };
        AutomationProperties.SetName(hubSteamNote, L.T("Ajustes ainda não aplicados na Steam"));
        AutomationProperties.SetLiveSetting(hubSteamNote, AutomationLiveSetting.Polite);
        var body = new ScrollViewer { Name = "LHubBody", Padding = new Thickness(0, 0, 8, 0), Content = new StackPanel { Margin = new Thickness(32, 14, 24, 28), Children = { hubSteamNote, hubSectionTitle, hubBodyHost } } };

        hubNavColumn = new ColumnDefinition(240, GridUnitType.Pixel);
        var lower = new Grid { Children = { navBorder, body } };
        lower.ColumnDefinitions.Add(hubNavColumn); lower.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        Grid.SetColumn(body, 1);
        hubHost = new Grid { Name = "LGameHub", IsVisible = false, RowDefinitions = new("Auto,*"), Children = { hubHero, lower } };
        Grid.SetRow(lower, 1);
        AutomationProperties.SetName(hubHost, L.T("Página do jogo"));
        hubHost.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = IlmenyxTheme.Premium }];
        Children.Add(hubHost);
        PaintHubNav();
    }

    // ---------------------------------------------------------------- items

    private void BuildHubItems(HubParts h)
    {
        void Add(string section, string id, string label, string help, Func<string> value, Control[] editor, Func<bool>? changed = null, Action<GameProfile>? restore = null, Func<bool>? visible = null, bool advanced = false)
        {
            if (!HubSections.Any(x => x.Key == section)) return; // a section this platform does not show (Proton and Wine on Windows)
            var it = new HubItem { Id = id, Section = section, Label = label, Help = help, Value = value, Editor = editor, Visible = visible, Advanced = advanced };
            if (changed is not null) it.Changed = changed;
            if (restore is not null) it.Restore = () => RestoreProfile(restore);
            hubItems.Add(it);
        }
        GameProfile P() => profile ?? new GameProfile();
        static bool linuxOnly() => !OperatingSystem.IsWindows(); // GPU choice, GameMode, MangoHud, uinput emulation: nothing of this exists on Windows
        string Mode(string v) => v switch { "full" => L.T("Tela cheia"), "borderless" => L.T("Sem bordas"), "window" => L.T("Janela"), _ => L.T("Padrão do jogo") };
        string Plain(string v) => v is "" or "default" or "0" ? L.T("Padrão") : v;

        // Desempenho
        Add("perf", "plan", L.T("Perfil de energia"), L.T("Alto desempenho só enquanto joga"), () => OnOff(P().HighPerfPlan), [chkPlan], () => P().HighPerfPlan, p => p.HighPerfPlan = false);
        Add("perf", "gpu", L.T("GPU dedicada"), L.T("Usa a placa de vídeo mais forte (PRIME offload)"), () => multiGpu ? OnOff(P().GpuHigh) : L.T("Uma só GPU"), [chkGpu], () => multiGpu && P().GpuHigh, p => p.GpuHigh = false, linuxOnly);
        Add("perf", "gamemode", L.T("GameMode"), L.T("Ajusta o sistema para jogos enquanto o jogo roda"), () => chkGameMode.IsEnabled ? OnOff(P().GameMode) : L.T("Não instalado"), [chkGameMode], () => P().GameMode, p => p.GameMode = false, linuxOnly);
        Add("perf", "mango", L.T("MangoHud"), L.T("Mostra o desempenho na tela do jogo"), () => chkMango.IsEnabled ? OnOff(P().MangoHud) : L.T("Não instalado"), [chkMango, mangoFlatpakBox], () => P().MangoHud, p => p.MangoHud = false, linuxOnly);
        Add("gfx", "borderless", L.T("Avisos do Ilmenyx sobre o jogo"), L.T("Tela cheia sem borda, para as conquistas aparecerem"), () => OnOff(P().BorderlessNotices), [chkBorderless, borderlessNote], () => P().BorderlessNotices, p => { p.BorderlessNotices = false; BorderlessMode.Restore(p.BorderlessUndo, new WindowsPrefsRegistry()); p.BorderlessUndo = []; }, () => OperatingSystem.IsWindows());
        Add("perf", "measure", L.T("Medir FPS"), L.T("Grava o FPS sem mostrar nada na tela"), () => OnOff(P().MeasureFps), [chkMeasure, measureNote], () => !P().MeasureFps, p => p.MeasureFps = true, () => chkMeasure.IsVisible);
        Add("perf", "guard", L.T("Proteção contra travamento"), L.T("Vsync em tela cheia (notebook com NVIDIA)"), () => OnOff(P().FullscreenGuard), [chkGuard], () => !P().FullscreenGuard, p => p.FullscreenGuard = true, () => chkGuard.IsVisible);
        Add("perf", "exe", L.T("Executável do jogo"), L.T("Descoberto sozinho; informe só se errar"), () => Path.GetFileName(P().ExePath ?? current?.ExePath ?? "") is { Length: > 0 } n ? n : L.T("Automático"),
            [LiveNote(L.T("Feche o jogo para trocar o executável."), new Thickness(0, 0, 0, 6)), exeText, exePath, new Border { Height = 8 }, h.ExeActions], () => P().ExePath is { Length: > 0 },
            p => { p.ExePath = null; exePath.Text = current?.ExePath ?? ""; }, advanced: true);

        // Proton e Wine
        bool win() => current?.IsWindowsManual == true && !OperatingSystem.IsWindows(); // "Windows game run with Proton": false on Windows itself
        bool steamGame() => current?.IsSteam == true;
        Add("proton", "runner", L.T("Versão do Proton ou Wine"), L.T("Quem roda este jogo de Windows"), () => protonName is { Length: > 0 } n ? n : L.T("Automático"), [runnerPanel], () => P().Runner is { Length: > 0 }, p => p.Runner = null, win);
        Add("proton", "steamproton", L.T("Proton da Steam"), L.T("Escolhido nas propriedades do jogo, na Steam"), () => protonName is { Length: > 0 } n ? n : L.T("Padrão da Steam"),
            [new TextBlock { Text = L.T("A versão do Proton deste jogo é escolhida na Steam (Propriedades, Compatibilidade). O Ilmenyx só mostra qual está em uso."), Foreground = Palette.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap }], visible: () => steamGame() && !OperatingSystem.IsWindows());
        Add("proton", "prefix", L.T("Prefixo do Wine"), L.T("O “C:” do jogo"), () => prefixText.Text ?? "", [prefixPanel], () => P().WinePrefix is { Length: > 0 }, p => p.WinePrefix = null, win);
        Add("proton", "steamid", L.T("ID Steam do jogo"), L.T("Aplica as correções conhecidas do Proton"), () => P().ProtonGameId ?? L.T("Não informado"), [suggestBox, protonIdPanel], () => P().ProtonGameId is { Length: > 0 }, p => { p.ProtonGameId = null; protonId.Text = ""; }, win);
        Add("proton", "wayland", L.T("Wayland nativo (experimental)"), L.T("O jogo abre direto no Wayland, sem XWayland"), () => OnOff(P().ProtonWayland), [chkWayland], () => P().ProtonWayland, p => p.ProtonWayland = false, () => extrasBox.IsVisible, advanced: true);
        Add("proton", "lowlat", L.T("Baixa latência (experimental)"), L.T("NVIDIA Reflex pelo DXVK-NVAPI"), () => OnOff(P().LowLatency), [chkLowLat, extrasNote], () => P().LowLatency, p => p.LowLatency = false, () => extrasBox.IsVisible, advanced: true);

        // Gráficos
        // Windows: Epic (shortcut) and Riot (client) games do not receive graphics arguments; only "source" has one for the refresh rate.
        bool graphicsSent() => !(OperatingSystem.IsWindows() && ShortcutOrClient());
        bool hzSent() => !OperatingSystem.IsWindows() || graphicsSent() && GameLaunchOptions.WithAutoStyle(P(), autoStyle).Style == "source";
        Add("gfx", "winmode", L.T("Modo de janela"), L.T("Como o jogo abre"), () => Mode(P().WinMode), [h.ModeW], () => P().WinMode != "default", p => p.WinMode = "default", graphicsSent);
        Add("gfx", "res", L.T("Resolução"), L.T("Enviada ao jogo na abertura"), () => Plain(P().Res), [h.ResW], () => P().Res != "default", p => p.Res = "default", graphicsSent);
        Add("gfx", "hz", L.T("Taxa de atualização"), L.T("Padrão do jogo, a menos que você escolha"), () => P().Hz > 0 ? P().Hz + " Hz" : L.T("Padrão"), [h.HzW], () => P().Hz > 0, p => p.Hz = 0, hzSent);
        Add("gfx", "quality", L.T("Qualidade no jogo"), L.T("O que você usa lá dentro; só organiza o histórico"), () => detectedQuality is { Level.Length: > 0 } d && P().GfxPreset == "" ? QualityLabel(d.Preset ?? d.Level) : P().GfxPreset is { Length: > 0 } m ? QualityLabel(m) : L.T("Automático"),
            [h.QualityNote, LiveNote(), qualityDetected, qualityActive, h.PresetW], () => P().GfxPreset is { Length: > 0 }, p => p.GfxPreset = "");
        Add("gfx", "upscale", L.T("Upscaling (DLSS / FSR)"), L.T("O que você usa dentro do jogo; não é aplicado"), () => P().GfxUpscaling switch { "Native" => L.T("Nativo"), "Quality" => L.T("Qualidade"), "Performance" => L.T("Desempenho"), _ => L.T("Não informado") }, [h.UpW], () => P().GfxUpscaling is { Length: > 0 }, p => p.GfxUpscaling = "", advanced: true);
        Add("gfx", "style", L.T("Formato dos argumentos"), L.T("Automático pelo motor do jogo"), () => !GameLaunchOptions.StyleIsExplicit(P()) && engine is not null ? engine.Name + L.T(" (automático)") : P().Style switch { "unity" => "Unity", "unreal" => "Unreal", _ => "Source" },
            [h.StyleW, styleAuto], () => GameLaunchOptions.StyleIsExplicit(P()), p => { p.Style = "source"; p.StyleChosen = false; }, graphicsSent, advanced: true);
        Add("gfx", "extra", L.T("Argumentos extras"), L.T("Adicionados ao fim da linha"), () => string.IsNullOrWhiteSpace(P().Extra) ? L.T("Nenhum") : P().Extra, [extra, h.ExtraPresets], () => !string.IsNullOrWhiteSpace(P().Extra), p => { p.Extra = ""; extra.Text = ""; }, () => !(OperatingSystem.IsWindows() && current is { Store: "Epic", LaunchUri: not null }), advanced: true);

        // Controle
        Add("controller", "accepts", L.T("Este jogo aceita controle"), L.T("Mostra o ícone de controle na capa"), () => StoreSupportOf(current ?? new LibGame("", "", "", "")) is var s && s != StoreControllerSupport.Unknown ? (InfoOf(current!).Source == ControllerSource.Gog ? L.T("Aceita, pela GOG") : s == StoreControllerSupport.Full ? L.T("Completo, pela loja") : L.T("Parcial, pela loja")) : OnOff(P().AcceptsController),
            [storeControllerNote, chkAccepts], () => P().AcceptsController, p => p.AcceptsController = false);
        Add("controller", "kbm", L.T("Controle como teclado e mouse"), L.T("Só enquanto o jogo, aberto pelo Ilmenyx, roda"), () => OnOff(P().KeyboardMouseOn), [kbmBox], () => P().KeyboardMouseOn, p => p.KeyboardMouseOn = false, () => current?.IsSteam == false && !AntiCheatClient(current));
        Add("controller", "emulate", L.T("Emulação e ajustes dos analógicos"), L.T("Emular Xbox, zona morta, curva e botões"), () => EmulationSummary(P()), [emuCardNote, emuSteamHint, emuBox],
            () => P().EmulateAs is not null || P().ControllerDeadzone is not null || P().ResponseCurve is not null || P().ButtonRemap is { Count: > 0 },
            p => { p.EmulateAs = null; p.ControllerDeadzone = null; p.ResponseCurve = null; p.ButtonRemap = null; }, linuxOnly);

        // Programas auxiliares
        Add("helpers", "helpers", L.T("Programas abertos com o jogo"), L.T("Abrem antes do jogo e podem fechar junto"), () => P().Helpers.Count == 0 ? L.T("Nenhum") : P().Helpers.Count == 1 ? L.T("1 programa") : P().Helpers.Count + L.T(" programas"),
            [LiveNote(), h.HelpNote, helpers, helperPath, h.HelpAdd], () => P().Helpers.Count > 0, p => { p.Helpers = []; });

        // Gerenciar
        Add("manage", "cover", L.T("Capa"), L.T("Imagem da biblioteca e desta página"), CoverSummary,
            [(Control)CoverBody(h.CoverCard)], () => GameCovers.Of(P(), banner: false) is not null || GameCovers.Of(P(), banner: true) is not null);
        hubItems[^1].Restore = () => { if (current is { } g) ChangeCover(g, p => p.CoverPath = p.BannerPath = null, L.T("Imagens restauradas.")); }; hubItems[^1].First = coverSides[0].File;
        Add("manage", "collections", L.T("Coleções"), L.T("Listas para organizar e filtrar a biblioteca"), CollectionsSummary,
            [collectionRows, new Border { Height = 6 }, collectionName, collectionProblem, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0), Children = { collectionSave, collectionCancel } }]);
        Add("manage", "achfix", L.T("Conquistas"), L.T("Lista criada pelo Ilmenyx na pasta do jogo"), () => L.T("Correção aplicada"), [achFixBox], visible: () => achFixBox.IsVisible);
    }

    private static Control CoverBody(Border card)
    {
        var inner = (StackPanel)card.Child!; card.Child = null;
        if (inner.Children.Count > 0) inner.Children.RemoveAt(0); // the card title: the row says it
        return inner;
    }

    private static string EmulationSummary(GameProfile p)
    {
        string who = p.EmulateAs == ControllerEmulationModel.Xbox360 ? "Xbox 360" : p.EmulateAs == ControllerEmulationModel.XboxOne ? L.T("Xbox Series") : L.T("Original");
        return p.ButtonRemap is { Count: > 0 } || p.ControllerDeadzone is not null || p.ResponseCurve is not null ? who + L.T(" + ajustes") : who;
    }

    /// <summary>Writes the default of one setting into the profile and reloads the controls from it.</summary>
    private void RestoreProfile(Action<GameProfile> reset)
    {
        if (profile is null || current is null) return;
        reset(profile); SaveProfile(current, profile);
        SyncControls(profile); RebuildHelpers();
        if (current.IsWindowsManual) { LoadRunner(profile); protonName = LinuxGameExtras.RunnerLabel(profile.Runner, (UmuProton ?? (() => LinuxGameExtras.UmuProtonName()))(), (GeProton ?? (() => LinuxGameExtras.GeProtonName()))()); }
        UpdateMeasure(); UpdateQualityActive(); RefreshBadge(current);
        if (!SyncControllerChip() && filter == GameFilter.Controller) Filter();
        UpdatePreview();
    }

    /// <summary>Syncs the controls with the profile without saving (what Select does when a game is chosen, for the controls a restore can touch).</summary>
    private void SyncControls(GameProfile p)
    {
        bool was = loading; loading = true;
        chkBorderless.IsChecked = p.BorderlessNotices; chkPlan.IsChecked = p.HighPerfPlan; chkGpu.IsChecked = p.GpuHigh && multiGpu; chkGameMode.IsChecked = p.GameMode; chkMango.IsChecked = p.MangoHud; chkMeasure.IsChecked = p.MeasureFps; chkGuard.IsChecked = p.FullscreenGuard;
        modeChips!.Select(p.WinMode); resChips!.Select(p.Res); hzChips!.Select(p.Hz); styleChips!.Select(p.Style); gfxPresetChips!.Select(p.GfxPreset ?? ""); gfxUpChips!.Select(p.GfxUpscaling ?? ""); extra.Text = p.Extra;
        emuChips!.Select(p.EmulateAs ?? ""); emuDeadzone.Value = p.ControllerDeadzone ?? 0; curveChips!.Select(ResponseCurves.Normalize(p.ResponseCurve)); ShowRemap(p); chkAccepts.IsChecked = p.AcceptsController;
        emuBox.IsVisible = current?.IsSteam != true && !p.KeyboardMouseOn; ShowKeyboardMouse(p);
        chkWayland.IsChecked = p.ProtonWayland; chkLowLat.IsChecked = p.LowLatency;
        loading = was;
    }

    // ---------------------------------------------------------------- sections

    private StackPanel BuildHubSection(string key, HubParts h)
    {
        var panel = new StackPanel { Name = "LHubSection_" + key, Spacing = 10 };
        if (key == "perf") { h.Measured.Margin = new Thickness(0, 0, 0, 4); h.Measured.IsVisible = !OperatingSystem.IsWindows(); panel.Children.Add(LiveNote()); panel.Children.Add(h.Measured); } // FPS is not measured on Windows
        if (key == "gfx") panel.Children.Add(hubEngineNote);
        if (key == "manage") panel.Children.Add(new WrapPanel { Name = "LManageActions", ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { gameShortcut, renameGame, removeGame, hideGame } });
        if (key == "proton") panel.Children.Add(new TextBlock { Name = "LHubNoProton", Text = L.T("Este jogo roda direto no Linux: não usa Proton nem Wine."), Foreground = Palette.Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap, IsVisible = false });
        var advanced = new StackPanel { Spacing = 10, IsVisible = false };
        foreach (var it in hubItems.Where(i => i.Section == key))
        {
            BuildRow(it);
            (it.Advanced ? advanced : panel).Children.Add(it.Row);
        }
        if (hubItems.Any(i => i.Section == key && i.Advanced))
        {
            var toggle = new Button { Name = "LHubAdvanced_" + key, FontSize = 13, Foreground = Palette.AccentText, Background = Brushes.Transparent, Padding = new Thickness(2, 6), HorizontalAlignment = HorizontalAlignment.Left };
            string k = key; toggle.Click += (_, _) => SetAdvanced(k, !advanced.IsVisible);
            hubAdvancedToggles[key] = toggle; panel.Children.Add(toggle);
            var box = new Border { Child = advanced }; hubAdvancedBoxes[key] = box; panel.Children.Add(box);
            PaintAdvancedToggle(key);
        }
        if (key == "perf") advanced.Children.Add(h.PerfNote);
        if (key == "gfx")
        {
            var line = new StackPanel { Spacing = 6, Children = { UiKit.Label(L.T("LINHA FINAL")), h.Code, steamBox, gfxNote } };
            advanced.Children.Add(line);
        }
        return panel;
    }

    private void SetAdvanced(string key, bool on)
    {
        if (!hubAdvancedBoxes.TryGetValue(key, out var box)) return;
        ((StackPanel)box.Child!).IsVisible = on; PaintAdvancedToggle(key);
    }

    private void PaintAdvancedToggle(string key)
    {
        bool on = ((StackPanel)hubAdvancedBoxes[key].Child!).IsVisible;
        hubAdvancedToggles[key].Content = on ? L.T("Ocultar avançado ▴") : L.T("Mostrar avançado ▾");
        AutomationProperties.SetName(hubAdvancedToggles[key], on ? L.T("Ocultar avançado") : L.T("Mostrar avançado"));
    }

    private void BuildRow(HubItem it)
    {
        it.Dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Palette.Warn, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsVisible = false };
        var label = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = it.Label, FontSize = 14, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center }, it.Dot } };
        var help = new TextBlock { Text = it.Help, FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
        it.ValueText = new TextBlock { FontSize = 14, Foreground = Palette.Fg, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280, VerticalAlignment = VerticalAlignment.Center };
        it.Chevron = new TextBlock { Text = "›", FontSize = 18, Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = IlmenyxTheme.Normal, Easing = IlmenyxTheme.Premium }] };
        var line = new Grid { ColumnDefinitions = new("*,Auto,18"), ColumnSpacing = 16, Children = { new StackPanel { Spacing = 2, Children = { label, help } }, it.ValueText, it.Chevron } };
        Grid.SetColumn(it.ValueText, 1); Grid.SetColumn(it.Chevron, 2);
        it.Toggle = new Button { Name = "LHubRow_" + it.Id, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(18, 13), CornerRadius = new CornerRadius(12), Content = line };
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) it.Toggle.Resources[key] = Palette.Hover;
        it.RestoreButton = new Button { Name = "LHubRestore_" + it.Id, Content = L.T("Restaurar padrão"), FontSize = 11, Padding = new Thickness(11, 5), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), IsVisible = false };
        AutomationProperties.SetName(it.RestoreButton, L.T($"Restaurar o padrão de {it.Label}"));
        it.RestoreButton.Click += (_, _) => RestoreDefault(it);
        var head = new Grid { ColumnDefinitions = new("*,Auto"), Children = { it.Toggle, it.RestoreButton } }; Grid.SetColumn(it.RestoreButton, 1);
        it.Body = new StackPanel { IsVisible = false, Margin = new Thickness(18, 0, 18, 16), Spacing = 4 };
        foreach (var c in it.Editor) it.Body.Children.Add(c);
        it.Row = new Border { Name = "LHubItem_" + it.Id, Background = Palette.Card, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = new StackPanel { Children = { head, it.Body } }, Tag = it };
        it.Toggle.Click += (_, _) => SetOpen(it, !it.Open);
        it.Toggle.GotFocus += (_, _) => it.Row.BorderBrush = Palette.Fg;
        it.Toggle.LostFocus += (_, _) => it.Row.BorderBrush = Palette.Line;
        AutomationProperties.SetName(it.Toggle, it.Label + ". " + it.Help);
    }

    private static void SetOpen(HubItem it, bool on)
    {
        it.Open = on; it.Body.IsVisible = on; if (on && it.First is { } first) XYFocus.SetDown(it.Toggle, first); else it.Toggle.ClearValue(XYFocus.DownProperty); it.Chevron.RenderTransform = TransformOperations.Parse(on ? "rotate(90deg)" : "rotate(0deg)");
        AutomationProperties.SetHelpText(it.Toggle, on ? L.T("Aberto") : L.T("Fechado"));
    }

    // ---------------------------------------------------------------- overview

    private void BuildHubOverview()
    {
        TextBlock Big(string name) => new() { Name = name, FontSize = 28, FontWeight = FontWeight.Bold, Foreground = Palette.Fg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock Note(string name) => new() { Name = name, FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        (ovFps, ovFpsNote, ovTime, ovTimeNote, ovCtl, ovCtlNote) = (Big("LOvFps"), Note("LOvFpsNote"), Big("LOvTime"), Note("LOvTimeNote"), Big("LOvControl"), Note("LOvControlNote"));
        ovCtl.FontSize = 20;
        Border OvCard(string label, TextBlock big, TextBlock note) => UiKit.Card(new StackPanel { Children = { UiKit.Label(label), big, note } }, new Thickness(0));
        var cards = new Grid { Name = "LOvCards", ColumnDefinitions = new(OperatingSystem.IsWindows() ? "*,*" : "*,*,*"), ColumnSpacing = 14, Children = { OvCard(L.T("TEMPO JOGADO"), ovTime, ovTimeNote), OvCard(L.T("CONTROLE"), ovCtl, ovCtlNote) } };
        ((StackPanel)ovTime.Parent!).Children.Add(ovSessions);
        if (!OperatingSystem.IsWindows()) cards.Children.Insert(0, OvCard(L.T("DESEMPENHO MEDIDO"), ovFps, ovFpsNote)); // no FPS measurement on Windows
        for (int i = 1; i < cards.Children.Count; i++) Grid.SetColumn(cards.Children[i], i);
        ovDiff = new StackPanel { Name = "LOvDiff", Spacing = 8 };
        hubOverview = new StackPanel { Name = "LHubSection_overview", Spacing = 12, Children = { cards, new TextBlock { Text = L.T("O QUE ESTÁ DIFERENTE DO PADRÃO"), FontSize = 12, Foreground = Palette.Muted, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.6, Margin = new Thickness(0, 10, 0, 0) }, ovDiff } };
    }

    private void RefreshOverview()
    {
        if (ovFps is null || current is null || profile is null) return;
        if (fpsGroups.Count > 0)
        {
            var g = fpsGroups[Math.Max(0, Math.Min(fpsGroups.Count - 1, fpsGroupBox.SelectedIndex))];
            ovFps.Text = L.T($"{g.TypicalFps:0} FPS"); ovFpsNote!.Text = L.T($"Faixa {g.P10Fps:0} a {g.P90Fps:0} · 1% low {g.Low1Fps:0}");
        }
        else { ovFps.Text = L.T("Sem medição"); ovFpsNote!.Text = L.T("A média aparece depois de jogar abrindo o jogo pelo Ilmenyx com Medir FPS ou MangoHud ligado."); }
        ovFps.FontSize = fpsGroups.Count > 0 ? 28 : 18;
        if (profile.PlayedSeconds >= 60)
        {
            ovTime!.Text = PlayTimeText(profile.PlayedSeconds); ovTime.FontSize = 28;
            ovTimeNote!.Text = profile.LastPlayed is { } last ? L.T($"última vez em {last.ToLocalTime():dd/MM/yyyy}") : "";
        }
        else { ovTime!.Text = L.T("Sem registro"); ovTime.FontSize = 18; ovTimeNote!.Text = L.T("Só conta o tempo dos jogos abertos pelo Ilmenyx."); }
        _ = ShowRecentSessionsAsync(current);
        var info = InfoOf(current); var store = info.Support;
        if (profile.KeyboardMouseOn) { ovCtl!.Text = L.T("Teclado e mouse"); ovCtlNote!.Text = L.T("O controle age como teclado e mouse neste jogo."); }
        else if (profile.EmulateAs is not null) { ovCtl!.Text = L.T($"Emula {EmulationSummary(profile).Split(" + ")[0]}"); ovCtlNote!.Text = profile.ButtonRemap is { Count: > 0 } ? L.T("Com botões remapeados.") : ""; }
        else if (profile.AcceptsController) { ovCtl!.Text = L.T("Aceita controle"); ovCtlNote!.Text = ControllerCover.SourceLabel(profile, store, info.Source) + "."; }
        else if (store != StoreControllerSupport.Unknown) { ovCtl!.Text = store == StoreControllerSupport.Full ? L.T("Aceita controle") : L.T("Controle parcial"); ovCtlNote!.Text = ControllerCover.SourceLabel(profile, store, info.Source) + "."; }
        else { ovCtl!.Text = L.T("Sem informação"); ovCtlNote!.Text = L.T("Marque “Este jogo aceita controle” em Controle, se aceitar."); }

        ovDiff!.Children.Clear();
        var diff = hubItems.Where(i => IsShown(i) && i.Changed()).ToList();
        if (diff.Count == 0) { ovDiff.Children.Add(new TextBlock { Text = L.T("Nada: este jogo usa o perfil padrão."), Foreground = Palette.Muted, FontSize = 13 }); return; }
        foreach (var it in diff)
        {
            var go = new Button
            {
                Name = "LOvRow_" + it.Id, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Palette.Card, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 13),
                Content = new Grid
                {
                    ColumnDefinitions = new("*,Auto,18"), ColumnSpacing = 16,
                    Children = { new StackPanel { Spacing = 2, Children = { new TextBlock { Text = it.Label, FontSize = 14, FontWeight = FontWeight.Medium }, new TextBlock { Text = SectionLabel(it.Section), FontSize = 12, Foreground = Palette.Muted } } },
                        new TextBlock { Text = it.Value(), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = "›", FontSize = 18, Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center } },
                },
            };
            var grid = (Grid)go.Content; Grid.SetColumn(grid.Children[1], 1); Grid.SetColumn(grid.Children[2], 2);
            AutomationProperties.SetName(go, L.T($"{it.Label}: {it.Value()}. Abrir em {SectionLabel(it.Section)}"));
            var item = it; go.Click += (_, _) => GoTo(item);
            ovDiff.Children.Add(go);
        }
    }

    // ---------------------------------------------------------------- refresh / navigation

    private bool ShortcutOrClient() => current is { Store: "Riot" } or { Store: "Epic", LaunchUri: not null };

    private bool IsShown(HubItem it) => it.Visible?.Invoke() ?? true;

    /// <summary>Repaints everything the hub shows from the profile (values, change dots, chips, engine note). Cheap; runs after every profile change.</summary>
    private void RefreshHub()
    {
        if (!showcase || hubHost is null || profile is null || current is null) return;
        foreach (var it in hubItems)
        {
            bool shown = IsShown(it), changed = shown && it.Changed();
            it.Row.IsVisible = shown; it.ValueText.Text = it.Value(); it.Dot.IsVisible = changed; it.RestoreButton.IsVisible = changed && it.Restore is not null;
        }
        if (hubSectionPanels.TryGetValue("proton", out var protonPanel) && protonPanel.Children.OfType<TextBlock>().FirstOrDefault(t => t.Name == "LHubNoProton") is { } none)
            none.IsVisible = !hubItems.Any(i => i.Section == "proton" && IsShown(i));
        PaintHubNav();
        // engine banner of the graphics section
        hubEngineNote.IsVisible = !(OperatingSystem.IsWindows() && ShortcutOrClient());
        hubEngineText.Text = engine is null ? L.T("Não identificamos o motor deste jogo. Se a resolução ou o modo de janela não mudarem, escolha o formato dos argumentos em Avançado.")
            : engine.HasLaunchStyle ? L.T($"Detectamos {engine.Name}: os argumentos já usam o formato dele. Alguns jogos ignoram a linha de comando e só obedecem ao próprio menu.")
            : L.T($"Detectamos {engine.Name}. ") + NoLaunchStyleNote;
        hubSteamNote.IsVisible = SteamOptionsPending();
        UpdateHubChips();
        if (hubSection == "overview") RefreshOverview();
    }

    /// <summary>True for a Steam game whose launch options in Steam differ from the ones this page would apply (same text Aplicar writes).</summary>
    private bool SteamOptionsPending()
    {
        if (current is not { IsSteam: true } || profile is null) return false;
        string want = SteamOptions(File.Exists(MangoHudLogReader.ConfigPath()) ? MangoHudLogReader.ConfigPath() : null);
        return GameLaunchOptions.SteamOptionsDiffer(want, hubSteamNow);
    }

    private void PaintHubNav()
    {
        foreach (var (key, b) in hubNav)
        {
            GamesWindow.PaintTab(b, key == hubSection);
            bool dot = key != "overview" && hubItems.Any(i => i.Section == key && IsShown(i) && i.Changed());
            if (b.Tag is Border d) d.Background = dot ? Palette.Warn : Brushes.Transparent;
            AutomationProperties.SetName(b, SectionLabel(key) + (dot ? ". " + L.T("Tem ajustes diferentes do padrão") : ""));
        }
    }

    private int ChangedCount() => hubItems.Count(i => IsShown(i) && i.Changed());

    private void UpdateHubChips()
    {
        hubChips.Children.Clear();
        if (current is not { } g) return;
        hubChips.Children.Add(UiKit.Tag(protonName is { Length: > 0 } r ? (g.Kind ?? g.Subtitle) + " · " + r : g.Subtitle, onImage: true));
        int n = ChangedCount();
        hubChips.Children.Add(UiKit.Tag(n == 0 ? L.T("Perfil padrão") : n == 1 ? L.T("1 alteração") : L.T($"{n} alterações"), onImage: true, name: "LHubChangesChip"));
        hubChips.Children.Add(UiKit.Tag(engine is null ? L.T("Motor não identificado") : engine.Name, onImage: true, name: "LHubEngineChip"));
        foreach (var t in hubChips.Children.OfType<Border>()) t.Margin = new Thickness(0, 0, 8, 0);
    }

    private void PaintHubHero(LibGame g, Bitmap? art)
    {
        hubTitle.Text = g.Name;
        hubArt.Background = art is null ? UiKit.HeroBrush() : new ImageBrush { Source = art, Stretch = Stretch.UniformToFill };
    }

    private void HubLayout(double width)
    {
        if (hubNavColumn is null) return;
        hubNavColumn.Width = new GridLength(width < 1000 ? 200 : 240);
        hubHero.MinHeight = width < 1000 ? 170 : 200;
    }

    /// <summary>Shows a section with a short fade (220 ms).</summary>
    public void ShowSection(string key)
    {
        if (!hubSectionPanels.TryGetValue(key, out var panel)) return;
        hubSection = key; PaintHubNav();
        hubSectionTitle.Text = SectionLabel(key);
        if (key == "overview") RefreshOverview();
        var host = hubBodyHost; host.Transitions = null; host.Opacity = 0; host.Child = panel;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { host.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = IlmenyxTheme.Normal, Easing = IlmenyxTheme.Premium }]; host.Opacity = 1; }, Avalonia.Threading.DispatcherPriority.Render);
    }

    /// <summary>LB / RB: the next or previous section.</summary>
    public void HubCycleSection(int step)
    {
        if (!HubOpen) return;
        int i = Array.FindIndex(HubSections, s => s.Key == hubSection);
        ShowSection(HubSections[(i + step + HubSections.Length) % HubSections.Length].Key);
    }

    private void GoTo(HubItem it)
    {
        ShowSection(it.Section);
        if (it.Advanced) SetAdvanced(it.Section, true);
        SetOpen(it, true);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { it.Row.BringIntoView(); it.Toggle.Focus(NavigationMethod.Directional); }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The setting of the row that holds the keyboard focus (its summary, restore button or any control inside), or null.</summary>
    private HubItem? FocusedHubItem()
    {
        for (Visual? v = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual; v is not null; v = v.GetVisualParent())
            if (v is Border { Tag: HubItem it }) return it;
        return null;
    }

    /// <summary>Ⓨ: restores the default of the focused setting, after asking. False when there is nothing to restore there.</summary>
    public async Task<bool> HubRestoreFocusedAsync()
    {
        if (!HubOpen || FocusedHubItem() is not { } it || !IsShown(it) || !it.Changed() || it.Restore is null) return false;
        if (owner() is { } window && !await ConfirmDialog.AskAsync(window, L.T($"Restaurar o padrão de “{it.Label}”?"), L.T($"Valor atual: {it.Value()}. O ajuste volta ao que o jogo usa sem o Ilmenyx mexer."), L.T("Restaurar"), L.T("Cancelar"))) return true;
        RestoreDefault(it);
        return true;
    }

    /// <summary>The restore buttons hide once there is nothing to restore: the focus goes to the setting's row instead of nowhere.</summary>
    private void RestoreDefault(HubItem it)
    {
        it.Restore?.Invoke();
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Window) it.Toggle.Focus(NavigationMethod.Directional);
    }

    // ---------------------------------------------------------------- open / close

    /// <summary>Opens the page of the selected game over the library (a ~320 ms fade-in); the library is hidden meanwhile.</summary>
    public void OpenHub()
    {
        if (!showcase || current is null || HubOpen) return;
        foreach (var it in hubItems) SetOpen(it, false);
        foreach (var k in hubAdvancedBoxes.Keys) SetAdvanced(k, false);
        hubHost.Opacity = 0; hubHost.IsVisible = true; vitrine.IsVisible = false;
        hubSteamNow = current.IsSteam ? steam.GetLaunchOptions(current.Id) : null;
        RefreshHub(); ShowSection("overview");
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { hubHost.Opacity = 1; hubPlay.Focus(NavigationMethod.Directional); }, Avalonia.Threading.DispatcherPriority.Render);
        UpdateButtons(); RaiseHubChanged();
    }

    /// <summary>Back to the library; the focus returns to the game's cover unless another page took over.</summary>
    public void CloseHub(bool restoreFocus = true)
    {
        if (!HubOpen) return;
        hubHost.IsVisible = false; vitrine.IsVisible = true; RaiseHubChanged();
        if (restoreFocus) { if (current is { } g) Avalonia.Threading.Dispatcher.UIThread.Post(() => FocusTile(g, directional: true), Avalonia.Threading.DispatcherPriority.Loaded); else settingsBtn.Focus(); }
    }

    private void UpdateHubButtons()
    {
        if (!showcase || hubPlay is null) return;
        bool focusedPlay = hubPlay.IsFocused;
        hubPlay.Content = play.Content; hubPlay.IsEnabled = play.IsEnabled;
        hubStop.IsVisible = stopWatch.IsVisible; hubClose.IsVisible = closeGame.IsVisible; hubProgress.IsVisible = playProgress.IsVisible;
        if (focusedPlay && !hubPlay.IsEnabled) (hubStop.IsVisible ? hubStop : hubBack).Focus();
    }
}
