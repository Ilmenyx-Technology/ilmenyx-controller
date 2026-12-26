// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// "Controles": test, vibration and stick calibration of connected gamepads (read-only evdev on Linux, XInput and raw HID on Windows; rumble only on click). Method: docs/controles.md.
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;
using Path = Avalonia.Controls.Shapes.Path;

namespace Ilmenyx.Desktop;

/// <summary>Everything the page needs from outside (injectable: the smoke test never opens a real device).</summary>
public sealed record ControllersServices(
    Func<IReadOnlyList<GamepadInfo>> Enumerate,
    Func<GamepadInfo, Action<GamepadState>, CancellationToken, Task> Read,
    Func<GamepadInfo, ushort, ushort, int, CancellationToken, Task<bool>> Rumble,
    Func<GamepadInfo, GamepadBattery?> Battery,
    Func<GamepadInfo, GamepadLight?> Light,
    Func<GamepadInfo, int, int, int, bool> SetLight)
{
    /// <summary>Whether /dev/uinput can be opened for writing (virtual pads), and the games marked for emulation (name, mode id, Steam game) and the real pads emulated right now.</summary>
    public Func<bool> UinputAccess { get; init; } = () => false;
    public Func<IReadOnlyList<MarkedGame>> MarkedGames { get; init; } = () => [];
    public Func<IReadOnlyList<string>> ActivePads { get; init; } = () => [];
    /// <summary>Touchpad and motion-sensors nodes of the selected pad (path from <see cref="GamepadInfo"/>): read-only loops, see <see cref="LinuxGamepads"/>.</summary>
    public Func<string, Action<TouchpadState>, CancellationToken, Task> ReadTouchpad { get; init; } = (_, _, _) => Task.CompletedTask;
    public Func<string, Action<MotionSample>, CancellationToken, Task> ReadMotion { get; init; } = (_, _, _) => Task.CompletedTask;
    /// <summary>The "Avisos e atalhos" preferences: low-battery alerts and the controller hotkey. The default keeps them in memory (the real services use the settings file).</summary>
    public Func<(bool BatteryAlerts, HotkeyMode Hotkey)> LoadPrefs { get; init; } = () => (true, HotkeyMode.Off);
    public Action<bool, HotkeyMode> SavePrefs { get; init; } = (_, _) => { };
    /// <summary>Names the user gave to pads (by <see cref="GamepadInfo.Id"/>) and the save of one (null name restores the original). "Desligar" for a Bluetooth pad: true when BlueZ confirmed.</summary>
    public Func<IReadOnlyDictionary<string, string>> LoadNames { get; init; } = () => new Dictionary<string, string>();
    public Action<string, string?> SaveName { get; init; } = (_, _) => { };
    public Func<GamepadInfo, CancellationToken, Task<bool>> Disconnect { get; init; } = (_, _) => Task.FromResult(false);

    public static ControllersServices Real()
    {
        if (OperatingSystem.IsWindows()) return Windows(WindowsGamepads.Default); // no virtual pad, so no marked games either; Bluetooth pads cannot be switched off from here
        if (!OperatingSystem.IsLinux()) return new(() => [], (_, _, _) => Task.CompletedTask, (_, _, _, _, _) => Task.FromResult(false), _ => null, _ => null, (_, _, _, _) => false);
        var fs = new GamepadFs();
        return new(() => LinuxGamepads.EnumerateNamed(fs), LinuxGamepads.RunAsync, LinuxGamepads.RumbleAsync, g => LinuxGamepads.ReadBattery(fs, g), g => LinuxGamepads.ReadLight(fs, g), (g, r, gr, b) => LinuxGamepads.SetLight(fs, g, r, gr, b))
        {
            UinputAccess = UinputGamepad.HasAccess, MarkedGames = Marked, ActivePads = () => ControllerEmulation.ActivePads,
            ReadTouchpad = LinuxGamepads.RunTouchpadAsync, ReadMotion = LinuxGamepads.RunMotionAsync, LoadPrefs = Prefs, SavePrefs = SavePrefsFile, LoadNames = () => IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).ControllerNames, SaveName = SaveNameFile, Disconnect = BluetoothPads.DisconnectAsync,
        };
    }

    /// <summary>The services over the Windows pads (the simulator passes pads fed by raw reports).</summary>
    public static ControllersServices Windows(WindowsGamepads pads) => new(pads.EnumerateNamed, pads.RunAsync, pads.RumbleAsync, pads.ReadBattery, pads.ReadLight, pads.SetLight)
    {
        ReadTouchpad = pads.RunTouchpadAsync, ReadMotion = pads.RunMotionAsync, LoadPrefs = Prefs, SavePrefs = SavePrefsFile, LoadNames = () => IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).ControllerNames, SaveName = SaveNameFile,
    };

    private static (bool, HotkeyMode) Prefs() { var s = IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()); return (s.ControllerBatteryAlerts, HotkeyModes.Saved(s.ControllerHotkey, OperatingSystem.IsWindows())); }
    private static void SavePrefsFile(bool alerts, HotkeyMode mode)
    {
        try { IlmenyxSettings.Update(IlmenyxSettings.DefaultPath(), s => { s.ControllerBatteryAlerts = alerts; s.ControllerHotkey = HotkeyModes.Id(mode); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void SaveNameFile(string id, string? name)
    {
        try { IlmenyxSettings.Update(IlmenyxSettings.DefaultPath(), s => { if (name is null) s.ControllerNames.Remove(id); else s.ControllerNames[id] = name; }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static IReadOnlyList<MarkedGame> Marked()
    {
        var s = IlmenyxSettings.Load(IlmenyxSettings.DefaultPath());
        return s.GameProfiles.Where(kv => ControllerEmulationModel.ShouldRun(kv.Value.EmulateAs, kv.Value.Corrections)).Select(kv =>
        {
            int i = kv.Key.IndexOf(':'); string store = i < 0 ? "" : kv.Key[..i], id = i < 0 ? kv.Key : kv.Key[(i + 1)..];
            string name = store == "Manual" ? s.CustomGames.FirstOrDefault(c => c.Exe == id) is { Name.Length: > 0 } c ? c.Name : System.IO.Path.GetFileNameWithoutExtension(id) : id;
            return new MarkedGame(name, kv.Value.EmulateAs ?? "", store == "Steam", ControllerEmulationModel.Summary(kv.Value.EmulateAs, kv.Value.Corrections));
        }).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

public sealed record MarkedGame(string Name, string Mode, bool Steam, string? Details = null);

public sealed class ControllersPage : StackPanel
{
    public enum PageMode { Test, Emulate, Rumble, Calibrate, Motion }
    /// <summary>True while the Controles page is open in Testar: the controller hotkey is ignored then (the user is pressing every button on purpose).</summary>
    public static volatile bool HotkeysSuppressed;
    private const double Pad = 190, TrailSize = 200;
    private readonly ControllersServices services;
    private readonly CancellationToken lifetime;
    private readonly ControllerDrawing drawing = new(GamepadFamily.Generic);
    private readonly Dictionary<PageMode, Button> pills = [];
    private readonly Dictionary<string, (Button Card, Border Ring, TextBlock Battery, GamepadInfo Info)> cards = [];
    private readonly StackPanel cardList = new() { Name = "CtrlList", Spacing = 12, Margin = new Thickness(8) };
    private readonly Grid body = new() { Name = "CtrlBody", ColumnSpacing = 18, RowSpacing = 18 };
    private readonly Border empty, errorBox;
    private readonly TextBlock errorText = new() { Name = "CtrlError", TextWrapping = TextWrapping.Wrap, Foreground = Palette.Warn, FontSize = 12.5 };
    private readonly Panel testView = new(), emulateView = new(), rumbleView = new(), calibView = new(), motionView = new();
    private readonly TextBlock pressed = new() { Name = "CtrlPressed", FontSize = 12.5, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly TextBlock selectedName = new() { Name = "CtrlSelectedName", FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<bool, (ProgressBar Bar, TextBlock Value)> triggers = [];
    private readonly StackPanel batteryBox = new() { Name = "CtrlBatteryBox", Spacing = 6 }, lightBox = new() { Name = "CtrlLightBox", Spacing = 6 };
    private readonly Button rumbleButton = UiKit.Primary("BtnRumble", L.T("Vibrar"), 18, 8);
    private readonly TextBlock rumbleStatus = new() { Name = "CtrlRumbleStatus", FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Slider deadzone = new() { Name = "CtrlDeadzone", Minimum = 0, Maximum = 0.5, Value = 0.1, SmallChange = 0.01, LargeChange = 0.05, MinWidth = 160 };
    private readonly TextBlock deadzoneText = new() { Name = "CtrlDeadzoneText", FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly Grid sticksGrid = new() { ColumnSpacing = 16, RowSpacing = 16 };
    private readonly StickView[] sticks = [new(true), new(false)];
    private Grid pillRow = null!;
    private readonly ReportRateMeter rate = new();
    private readonly TextBlock rateTest = new() { Name = "CtrlRateTest", FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center },
        rateCalib = new() { Name = "CtrlRateCalib", FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
    private int rateTicks;
    private CancellationTokenSource? touchCts, motionCts;
    private volatile TouchpadState? latestTouch; private volatile bool touchDirty;
    private readonly MotionFilter motion = new(); private readonly object motionLock = new(); private bool motionDirty;
    private readonly ControllerDrawing motionDrawing = new(GamepadFamily.Generic);
    private readonly Border motionTilt = new() { Name = "CtrlMotionTilt" };
    private readonly TextBlock motionNone = new() { Name = "CtrlMotionNone", Text = L.T("Este controle não envia dados de movimento."), Foreground = Palette.Warn, FontSize = 13, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Dictionary<string, (TextBlock Value, ProgressBar Bar)> motionRows = [];
    private UiKit.ChipGroup<string>? curveGroup;
    private (ushort Strong, ushort Weak) motors = (0xA000, 0xA000);

    private IReadOnlyList<GamepadInfo> list = [];
    private IReadOnlyDictionary<string, string> names = new Dictionary<string, string>();
    private readonly Dictionary<string, TextBlock> cardTitles = [];
    private readonly Button renameButton = new() { Name = "BtnCtrlRename", Padding = new Thickness(14, 6), FontSize = 12, CornerRadius = new CornerRadius(IlmenyxTheme.Pill) },
        restoreNameButton = new() { Name = "BtnCtrlRestoreName", Padding = new Thickness(14, 6), FontSize = 12, CornerRadius = new CornerRadius(IlmenyxTheme.Pill), IsVisible = false },
        disconnectButton = new() { Name = "BtnCtrlDisconnect", Padding = new Thickness(14, 6), FontSize = 12, CornerRadius = new CornerRadius(IlmenyxTheme.Pill), IsVisible = false };
    private readonly TextBlock actionStatus = new() { Name = "CtrlActionStatus", FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private GamepadInfo? selected;
    private CancellationTokenSource? run, readerCts;
    private DispatcherTimer? ui;
    private volatile GamepadState? latest; private volatile bool dirty, reading;
    private bool rumbling, narrow;
    private string? readError;

    public PageMode Mode { get; private set; } = PageMode.Test;
    public ControllerDrawing Drawing => drawing;
    public GamepadInfo? Selected => selected;
    public double DeadzoneValue => deadzone.Value;
    public bool IsReading => run is not null;

    public ControllersPage(ControllersServices services, CancellationToken lifetime)
    {
        this.services = services; this.lifetime = lifetime; names = Safe(services.LoadNames) ?? names;
        Children.Add(UiKit.PageHeader(L.T("Controles"), L.T("Teste botões, analógicos e vibração dos controles ligados a este PC. Só leitura: nada é alterado sem o seu clique.")));

        var pillPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Name = "CtrlPills" };
        AutomationProperties.SetName(pillPanel, L.T("Modo de exibição"));
        foreach (var (mode, label) in new[] { (PageMode.Test, L.T("Testar")), (PageMode.Emulate, L.T("Emular")), (PageMode.Rumble, L.T("Vibração")), (PageMode.Calibrate, L.T("Calibrar")), (PageMode.Motion, L.T("Movimento")) })
        {
            var b = new Button { Name = "CtrlPill_" + mode.ToString().ToLowerInvariant(), Content = label, FontSize = 13, FontWeight = FontWeight.Medium, Padding = new Thickness(15, 7), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderThickness = new Thickness(0), FocusAdorner = RoundFocus() };
            AutomationProperties.SetName(b, label); var m = mode; b.Click += (_, _) => SetMode(m);
            pills[mode] = b; pillPanel.Children.Add(b);
            if (mode == PageMode.Motion || mode == PageMode.Emulate && OperatingSystem.IsWindows()) b.IsVisible = false; // Movimento: only for pads that have motion sensors; Emular needs uinput (Linux)
        }
        pillPanel.KeyDown += (_, e) => ArrowFocus(pillPanel, e, Key.Left, Key.Right);
        KeyboardNavigation.SetTabNavigation(pillPanel, KeyboardNavigationMode.Once);
        pillRow = new Grid { Children = { pillPanel }, Margin = new Thickness(0, 0, 0, 14) };

        errorBox = new Border { Name = "CtrlErrorBox", IsVisible = false, CornerRadius = new CornerRadius(IlmenyxTheme.ContainerRadius), Padding = new Thickness(16, 12), Background = Palette.Card, BorderBrush = Palette.Warn, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 14), Child = errorText };
        empty = UiKit.Card(new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24), Children =
        {
            new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), Background = Palette.Hover, HorizontalAlignment = HorizontalAlignment.Center, Child = UiKit.Icon(Icons.Gamepad, 36, Palette.Muted) is var ic ? Center(ic) : null },
            new TextBlock { Text = L.T("Nenhum controle encontrado"), FontSize = 18, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Name = "CtrlEmptyHint", Text = L.T("Ligue um controle por USB ou Bluetooth. Ele aparece aqui sozinho, sem precisar reabrir o Ilmenyx."), Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 420 },
        } });
        empty.Name = "CtrlEmpty";

        // Left: cards. Center: the three views. Right: live facts and the Vibrar button.
        KeyboardNavigation.SetTabNavigation(cardList, KeyboardNavigationMode.Once); AutomationProperties.SetName(cardList, L.T("Controles conectados"));
        cardList.KeyDown += (_, e) => ArrowFocus(cardList, e, Key.Up, Key.Down);
        BuildTest(); BuildEmulate(); BuildRumble(); BuildCalibrate(); BuildMotion();
        var center = new StackPanel { Spacing = 18, Children = { new Panel { Children = { testView, emulateView, rumbleView, calibView, motionView } } } };
        var right = BuildRight();
        var left = new StackPanel { Spacing = 18, Children = { cardList, BuildPrefs() } };
        body.Children.Add(left); body.Children.Add(center); body.Children.Add(right);
        Relayout(false);
        body.SizeChanged += (_, e) => { if (e.NewSize.Width > 0) Relayout(e.NewSize.Width < 800); };

        Children.Add(pillRow); Children.Add(errorBox); Children.Add(body); Children.Add(empty);
        ShowList(); SetMode(PageMode.Test);

        // A hidden ancestor (the games window hides the page's scroll host) changes IsEffectivelyVisible without raising an event here, so watch IsVisible up the tree.
        List<Visual> watched = [];
        Window? window = null;
        void OnVisible(object? _, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty) Sync(); }
        void OnState(object? _, AvaloniaPropertyChangedEventArgs e) { if (e.Property == Window.WindowStateProperty) Sync(); }
        AttachedToVisualTree += (_, _) =>
        {
            foreach (var v in watched) v.PropertyChanged -= OnVisible;
            watched = [this, .. this.GetVisualAncestors()]; foreach (var v in watched) v.PropertyChanged += OnVisible;
            // Minimized windows are not looked at: stop reading, and resume when restored.
            if (window is not null) window.PropertyChanged -= OnState;
            window = TopLevel.GetTopLevel(this) as Window; if (window is not null) window.PropertyChanged += OnState;
            Dispatcher.UIThread.Post(Sync);
        };
        DetachedFromVisualTree += (_, _) => { foreach (var v in watched) v.PropertyChanged -= OnVisible; watched = []; if (window is not null) window.PropertyChanged -= OnState; window = null; Stop(); };
        lifetime.Register(() => Dispatcher.UIThread.Post(Stop));
    }

    /// <summary>Rounded focus ring inside the pill's own bounds (an outside ring is clipped by the page); the accent colour shows on the white active pill too.</summary>
    private static Avalonia.Controls.Templates.FuncTemplate<Control> RoundFocus() =>
        new(() => new Border { CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderBrush = Palette.Accent, BorderThickness = new Thickness(2), IsHitTestVisible = false });

    private static Control Center(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; return c; }

    private static void ArrowFocus(Panel panel, KeyEventArgs e, Key back, Key forward)
    {
        if (e.Key != back && e.Key != forward || TopLevel.GetTopLevel(panel)?.FocusManager?.GetFocusedElement() is not Control f) return;
        var items = panel.Children.OfType<Button>().Where(b => b.IsVisible).ToList(); int i = items.FindIndex(b => ReferenceEquals(b, f) || f.GetVisualAncestors().Contains(b));
        if (i < 0) return;
        items[Math.Clamp(i + (e.Key == forward ? 1 : -1), 0, items.Count - 1)].Focus(NavigationMethod.Directional); e.Handled = true;
    }

    private void Relayout(bool narrowNow)
    {
        narrow = narrowNow;
        body.ColumnDefinitions = narrow ? new("*") : new("230,*,280"); body.RowDefinitions = narrow ? new("Auto,Auto,Auto") : new("Auto");
        for (int i = 0; i < body.Children.Count; i++) { Grid.SetColumn(body.Children[i], narrow ? 0 : i); Grid.SetRow(body.Children[i], narrow ? i : 0); }
    }

    // ---- views ----------------------------------------------------------------------------------------------------------------------------------

    private void BuildTest()
    {
        var view = new Viewbox { Child = drawing, MaxWidth = 520, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, Margin = new Thickness(0, 6, 0, 10) };
        AutomationProperties.SetName(view, L.T("Desenho do controle: as partes acendem quando você as usa"));
        testView.Children.Add(UiKit.Card(new StackPanel { Spacing = 6, Children = { view, pressed, rateTest } }));
    }

    private void BuildMotion()
    {
        motionDrawing.Name = "CtrlMotionDrawing";
        motionTilt.Child = new Viewbox { Child = motionDrawing, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, MaxWidth = 380 };
        motionTilt.RenderTransformOrigin = RelativePoint.Center; motionTilt.RenderTransform = new Rotate3DTransform { Depth = 700 };
        AutomationProperties.SetName(motionTilt, L.T("Desenho do controle inclinado como o controle real"));
        var rows = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, label, max) in new[] { ("pitch", L.T("Frente/trás"), 90.0), ("roll", L.T("Lados"), 90.0), ("yaw", L.T("Giro"), 360.0) })
        {
            var value = new TextBlock { Name = "CtrlMotion_" + key, FontFamily = IlmenyxTheme.Mono, FontSize = 14, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            var bar = new ProgressBar { Name = "CtrlMotionBar_" + key, Minimum = key == "yaw" ? 0 : -max, Maximum = max, Height = 8, MinHeight = 8, Foreground = Palette.Fg, Background = Palette.Hover, CornerRadius = new CornerRadius(4) };
            AutomationProperties.SetName(bar, label);
            motionRows[key] = (value, bar);
            rows.Children.Add(new StackPanel { Spacing = 4, Children = { new Grid { ColumnDefinitions = new("*,Auto"), Children = { new TextBlock { Text = label, FontSize = 13, Foreground = Palette.Muted }, value } }, bar } });
            Grid.SetColumn(value, 1);
        }
        var zero = new Button { Name = "BtnMotionZero", Content = L.T("Zerar posição"), Padding = new Thickness(14, 6), FontSize = 12, CornerRadius = new CornerRadius(IlmenyxTheme.Pill), HorizontalAlignment = HorizontalAlignment.Left };
        zero.Click += (_, _) => { lock (motionLock) motion.Zero(); ShowMotion(); };
        rows.Children.Add(zero); rows.Children.Add(motionNone);
        rows.Children.Add(new TextBlock { Text = L.T("Incline e gire o controle: o desenho acompanha. \"Zerar posição\" faz a posição atual virar o ponto de partida. Só leitura dos sensores de movimento; o giro mostra a velocidade (°/s), não um ângulo."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 24, MinHeight = 260 };
        grid.Children.Add(new Border { Child = motionTilt, Margin = new Thickness(8), ClipToBounds = false }); grid.Children.Add(rows); Grid.SetColumn(rows, 1);
        motionView.Children.Add(UiKit.Card(new StackPanel { Spacing = 10, Children = { UiKit.Label(L.T("MOVIMENTO")), grid } }));
        ShowMotion();
    }

    private void ShowMotion()
    {
        double pitch, roll, yaw; bool silent;
        lock (motionLock) { pitch = motion.PitchDeg; roll = motion.RollDeg; yaw = motion.YawRate; silent = motion.Silent; }
        motionNone.IsVisible = silent;
        string D(double v) => v.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        motionRows["pitch"].Value.Text = D(pitch) + "°"; motionRows["pitch"].Bar.Value = Math.Clamp(pitch, -90, 90);
        motionRows["roll"].Value.Text = D(roll) + "°"; motionRows["roll"].Bar.Value = Math.Clamp(roll, -90, 90);
        motionRows["yaw"].Value.Text = $"{Math.Abs(yaw):0} °/s"; motionRows["yaw"].Bar.Value = Math.Min(360, Math.Abs(yaw));
        if (motionTilt.RenderTransform is Rotate3DTransform t) { t.AngleX = Math.Clamp(pitch, -70, 70); t.AngleY = Math.Clamp(roll, -70, 70); }
    }

    private Control BuildPrefs()
    {
        var (alerts, hotkey) = services.LoadPrefs();
        var check = new CheckBox { Name = "CtrlBatteryAlerts", Content = new TextBlock { Text = L.T("Avisar quando a bateria do controle estiver fraca (15% e 5%)"), TextWrapping = TextWrapping.Wrap, FontSize = 12.5 }, IsChecked = alerts };
        AutomationProperties.SetName(check, L.T("Avisar quando a bateria do controle estiver fraca (15% e 5%)"));
        HotkeyMode mode = hotkey;
        static string Label(HotkeyMode m) => m switch { HotkeyMode.GuideStart => L.T("Botão central + Start"), HotkeyMode.HoldGuide => L.T("Segurar o botão central por 3 s"), _ => L.T("Desligado") };
        var pillText = new TextBlock { Name = "CtrlHotkeyText", Text = Label(mode), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var chevron = UiKit.Icon(Icons.ChevronDown, 16, Palette.Muted); chevron.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(chevron, 1);
        var pill = new Button { Name = "CtrlHotkeyPill", CornerRadius = new CornerRadius(IlmenyxTheme.Pill), Padding = new Thickness(13, 7, 9, 7), BorderBrush = Palette.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { pillText, chevron } } };
        AutomationProperties.SetName(pill, L.T("Atalho no controle") + ": " + Label(mode));
        Flyout? flyout = null;
        var group = new UiKit.ChipGroup<HotkeyMode>("CtrlHotkeyPanel", [(L.T("Desligado"), HotkeyMode.Off), (L.T("Botão central + Start"), HotkeyMode.GuideStart), (L.T("Segurar o botão central por 3 s"), HotkeyMode.HoldGuide)], hotkey,
            m => { mode = m; pillText.Text = Label(m); AutomationProperties.SetName(pill, L.T("Atalho no controle") + ": " + Label(m)); services.SavePrefs(check.IsChecked == true, mode); flyout?.Hide(); });
        group.Panel.Orientation = Orientation.Vertical; group.Panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(group.Panel, L.T("Atalho no controle"));
        var content = new StackPanel { Name = "CtrlHotkeyFlyout", Width = 300, Spacing = 10, Background = Palette.Panel, Children =
        {
            new TextBlock { Text = OperatingSystem.IsWindows() ? L.T("Com um jogo aberto pelo Ilmenyx, o atalho abre um painel por cima dele, com volume, conquistas e a opção de fechar o jogo; aperte de novo para voltar. Sem jogo aberto, ele traz o Ilmenyx para a frente. Fica desativado enquanto você usa Testar nesta página.")
                : L.T("Atalho no controle (desligado por padrão): com o Ilmenyx aberto, abre o Ilmenyx ou, com um jogo aberto por ele, pergunta se deve fechar o jogo (A confirma, B cancela). Só leitura dos botões, nada é capturado. Fica desativado enquanto você usa Testar nesta página."), Foreground = Palette.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap },
            group.Panel,
        } };
        content.KeyDown += (_, e) => { if (e.Key == Key.Escape) { flyout?.Hide(); e.Handled = true; } };
        flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = content };
        BugButton.OpaquePopover(flyout, content);
        flyout.Closed += (_, _) => pill.Focus();
        pill.Flyout = flyout;
        check.IsCheckedChanged += (_, _) => services.SavePrefs(check.IsChecked == true, mode);
        return UiKit.Card(new StackPanel { Spacing = 8, Name = "CtrlPrefs", Children =
        {
            UiKit.Label(L.T("AVISOS E ATALHOS")), check,
            new TextBlock { Text = L.T("Atalho no controle"), FontSize = 12, Foreground = Palette.Muted }, pill,
        } });
    }

    private readonly TextBlock emuAccess = new() { Name = "CtrlEmuAccess", FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel emuAccessHelp = new() { Name = "CtrlEmuAccessHelp", Spacing = 8, IsVisible = false };
    private readonly TextBlock emuNow = new() { Name = "CtrlEmuNow", FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel emuGames = new() { Name = "CtrlEmuGames", Spacing = 4 };

    private void BuildEmulate()
    {
        var cmd = new TextBox { Name = "CtrlEmuCommand", Text = ControllerEmulationModel.UinputAccessCommand, IsReadOnly = true, FontFamily = IlmenyxTheme.Mono, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(cmd, L.T("Comando para liberar o /dev/uinput"));
        var copy = new Button { Name = "BtnCopyUinput", Content = L.T("Copiar comando"), Padding = new Thickness(12, 7), HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += async (_, _) => { if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(ControllerEmulationModel.UinputAccessCommand); };
        emuAccessHelp.Children.Add(new TextBlock { Text = L.T("O Linux só deixa criar um controle virtual a quem tem permissão no /dev/uinput. Cole o comando no Terminal (ele pede a sua senha; o Ilmenyx nunca roda isso sozinho). É a mesma regra que o pacote steam-devices instala. Depois, desconecte e reconecte o controle ou reinicie a sessão."), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Palette.Muted });
        emuAccessHelp.Children.Add(cmd); emuAccessHelp.Children.Add(copy);
        emulateView.Children.Add(UiKit.Card(new StackPanel { Spacing = 12, Children =
        {
            UiKit.Label(L.T("EMULAR COMO XBOX")),
            new TextBlock { Text = L.T("Alguns jogos só reconhecem controle Xbox. Em Configurações do jogo, seção Controle, escolha \"Emular como\": enquanto esse jogo estiver aberto pelo Ilmenyx, o seu controle aparece para ele como um Xbox. Ao fechar o jogo, tudo volta ao normal. Não há opção global e nada acontece ao abrir o Ilmenyx."), TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            new StackPanel { Spacing = 4, Children = { UiKit.Label(L.T("PERMISSÃO")), emuAccess, emuAccessHelp } },
            new StackPanel { Spacing = 4, Children = { UiKit.Label(L.T("AGORA")), emuNow } },
            new StackPanel { Spacing = 4, Children = { UiKit.Label(L.T("JOGOS MARCADOS")), emuGames } },
            new TextBlock { Text = L.T("Na Steam, use o Steam Input: o ambiente dos jogos da Steam não passa pelo Ilmenyx, então a emulação não vale para eles. Controles que já são Xbox só passam pelo Ilmenyx quando o jogo tem remapeamento, zona morta ou curva (com a mesma identidade). Edite tudo em Configurações do jogo, seção Controle."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap },
        } }));
    }

    private async Task RefreshEmulationAsync(CancellationToken ct)
    {
        var (access, games, active) = await Task.Run(() => (Safe(() => services.UinputAccess()), Safe(() => services.MarkedGames()) ?? [], Safe(() => services.ActivePads()) ?? []), ct);
        if (ct.IsCancellationRequested) return;
        emuAccess.Text = access ? L.T("Liberada: o Ilmenyx pode criar controles virtuais.") : L.T("Bloqueada: sem permissão para criar controles virtuais (/dev/uinput).");
        emuAccess.Foreground = access ? Palette.Success : Palette.Warn; emuAccessHelp.IsVisible = !access;
        emuNow.Text = active.Count > 0 ? L.T($"Emulando agora: {string.Join(", ", active)}.") : L.T("Nenhuma emulação ativa. Ela só existe enquanto um jogo marcado, aberto pelo Ilmenyx, está em execução.");
        emuGames.Children.Clear();
        if (games.Count == 0) emuGames.Children.Add(new TextBlock { Name = "CtrlEmuNoGames", Text = L.T("Nenhum jogo marcado ainda."), FontSize = 12.5, Foreground = Palette.Muted });
        foreach (var g in games)
            emuGames.Children.Add(new TextBlock { Text = $"{g.Name} · {g.Details ?? ControllerEmulationModel.Identity(g.Mode)?.Label ?? L.T("Original")}" + (g.Steam ? L.T(" (Steam: use o Steam Input)") : ""), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
    }

    private void BuildRumble()
    {
        var motorsGroup = new UiKit.ChipGroup<(ushort, ushort)>("CtrlMotorPanel", [(L.T("Os dois motores"), ((ushort)0xA000, (ushort)0xA000)), (L.T("Motor forte"), ((ushort)0xC000, (ushort)0)), (L.T("Motor fraco"), ((ushort)0, (ushort)0xC000))], motors, m => motors = m);
        AutomationProperties.SetName(motorsGroup.Panel, L.T("Motor da vibração"));
        rumbleView.Children.Add(UiKit.Card(new StackPanel { Spacing = 10, Children =
        {
            UiKit.Label(L.T("TESTE DE VIBRAÇÃO")),
            new TextBlock { Text = L.T("Escolha o motor e clique em Vibrar, no painel ao lado. Cada toque dura menos de meio segundo e só acontece quando você clica."), TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            motorsGroup.Panel,
            new TextBlock { Text = OperatingSystem.IsWindows() ? L.T("Se o controle não vibrar, ele pode não ter motores ou não aceitar vibração por aqui (é o caso do Pro Controller do Switch e de controles genéricos).") : L.T("Se o controle não vibrar, ele pode não ter motores ou o seu usuário pode não ter permissão de escrita nele. O Ilmenyx não usa sudo."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap },
        } }));
    }

    private void BuildCalibrate()
    {
        deadzone.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) { UpdateDeadzoneText(); foreach (var s in sticks) s.Deadzone = deadzone.Value; } };
        foreach (var s in sticks) s.Deadzone = deadzone.Value;
        AutomationProperties.SetName(deadzone, L.T("Zona morta (prévia)"));
        var reset = new Button { Name = "BtnCalibReset", Content = L.T("Limpar rastro"), Padding = new Thickness(14, 6), FontSize = 12, CornerRadius = new CornerRadius(IlmenyxTheme.Pill) };
        reset.Click += (_, _) => { foreach (var s in sticks) s.Reset(); };
        sticksGrid.ColumnDefinitions = new("*,*");
        for (int i = 0; i < 2; i++) { Grid.SetColumn(sticks[i], i); sticksGrid.Children.Add(sticks[i]); }
        sticksGrid.SizeChanged += (_, e) => { // two columns, or one under ~460 px
            bool one = e.NewSize.Width < 460 && e.NewSize.Width > 0;
            sticksGrid.ColumnDefinitions = one ? new("*") : new("*,*"); sticksGrid.RowDefinitions = one ? new("Auto,Auto") : new("Auto");
            for (int i = 0; i < 2; i++) { Grid.SetColumn(sticks[i], one ? 0 : i); Grid.SetRow(sticks[i], one ? i : 0); }
        };
        UpdateDeadzoneText();
        curveGroup = new UiKit.ChipGroup<string>("CtrlCurvePanel", [(L.T("Linear"), ResponseCurves.Linear), (L.T("Suave"), ResponseCurves.Soft), (L.T("Agressiva"), ResponseCurves.Aggressive)], ResponseCurves.Linear, c => { foreach (var s in sticks) s.Curve = c; });
        AutomationProperties.SetName(curveGroup.Panel, L.T("Curva de resposta (prévia)"));
        calibView.Children.Add(UiKit.Card(new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = L.T("Solte os analógicos e todos os botões para medir a deriva. Gire cada analógico em círculo, devagar, para medir a circularidade."), TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            sticksGrid, rateCalib,
            new StackPanel { Spacing = 4, Children = { deadzoneText, deadzone, curveGroup.Panel, new TextBlock { Name = "CtrlCalibNote", Text = OperatingSystem.IsWindows() ? L.T("Prévia: o ponto cheio é a posição com esta zona morta e esta curva; o ponto vazado é a posição real do analógico. Nada é alterado aqui nem nos jogos.") : L.T("Prévia: o ponto cheio é o que o jogo recebe com esta zona morta e esta curva; o ponto vazado é a posição real do analógico. Nada é alterado aqui: para valer num jogo, ajuste em Configurações do jogo, seção Controle."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } } },
            new WrapPanel { Children = { reset } },
        } }));
    }

    private void UpdateDeadzoneText() => deadzoneText.Text = L.T($"Zona morta: {(int)Math.Round(deadzone.Value * 100)}%");

    private Control BuildRight()
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(selectedName);
        renameButton.Content = L.T("Renomear"); restoreNameButton.Content = L.T("Restaurar nome"); disconnectButton.Content = L.T("Desligar");
        renameButton.Click += async (_, _) => await RenameAsync(); restoreNameButton.Click += async (_, _) => await RestoreNameAsync(); disconnectButton.Click += async (_, _) => await DisconnectAsync();
        panel.Children.Add(new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { renameButton, restoreNameButton, disconnectButton } });
        panel.Children.Add(actionStatus);
        panel.Children.Add(UiKit.Label(L.T("GATILHOS")));
        foreach (bool left in new[] { true, false })
        {
            string tag = left ? "L2" : "R2";
            var bar = new ProgressBar { Name = "CtrlBar" + tag, Minimum = 0, Maximum = 1, Height = 8, MinHeight = 8, MinWidth = 0, Foreground = Palette.Fg, Background = Palette.Hover, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Name = "Ctrl" + tag + "Value", Text = "0%", FontFamily = IlmenyxTheme.Mono, FontSize = 12, MinWidth = 40, TextAlignment = TextAlignment.Right };
            AutomationProperties.SetName(bar, tag);
            triggers[left] = (bar, value);
            var row = new Grid { ColumnDefinitions = new("28,*,Auto"), ColumnSpacing = 8, Children = { new TextBlock { Text = tag, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, bar, value } };
            Grid.SetColumn(bar, 1); Grid.SetColumn(value, 2); panel.Children.Add(row);
        }
        panel.Children.Add(UiKit.Label(L.T("BATERIA"))); panel.Children.Add(batteryBox);
        panel.Children.Add(UiKit.Label(L.T("LUZ"))); panel.Children.Add(lightBox);
        rumbleButton.Click += (_, _) => _ = RumbleAsync();
        panel.Children.Add(new StackPanel { Spacing = 6, Children = { rumbleButton, rumbleStatus } });
        return UiKit.Card(panel);
    }

    // ---- state ----------------------------------------------------------------------------------------------------------------------------------

    // ---- rename / disconnect ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Card titles, the selected name and the action buttons follow the names in the settings.</summary>
    private void RefreshNames(IReadOnlyList<GamepadInfo> found)
    {
        foreach (var g in found)
            if (cardTitles.TryGetValue(g.Id, out var t) && cards.TryGetValue(g.Id, out var c)) { t.Text = g.Name; AutomationProperties.SetName(c.Card, $"{g.Name}, {BusText(g.Bus)}"); }
        if (selected is { } sel && found.FirstOrDefault(g => g.Id == sel.Id) is { } now && now.Name != sel.Name) { selected = sel with { Name = now.Name }; selectedName.Text = now.Name; }
        if (selected is { } s2) ShowButtons(s2);
    }

    private void ShowButtons(GamepadInfo g)
    {
        restoreNameButton.IsVisible = names.ContainsKey(g.Id);
        disconnectButton.IsVisible = BluetoothPads.MacOf(g) is not null; // a USB pad cannot be powered off from the PC: nothing to offer
    }

    private void ShowActions(GamepadInfo g) { ShowButtons(g); actionStatus.IsVisible = false; }

    private void Say(string text) { actionStatus.Text = text; actionStatus.IsVisible = true; }

    private async Task RenameAsync()
    {
        if (selected is not { } g || TopLevel.GetTopLevel(this) as Window is not { } window) return;
        string? text = await TextInputDialog.AskAsync(window, L.T("Renomear controle"), L.T("Nome que aparece neste controle em todo o Ilmenyx"), g.Name, ControllerNames.MaxLength, L.T("Salvar"), "CtrlNameInput");
        if (text is null || selected?.Id != g.Id) { renameButton.Focus(); return; }
        if (ControllerNames.Clean(text) is { } clean) { names = new Dictionary<string, string>(names) { [g.Id] = clean }; services.SaveName(g.Id, clean); RefreshNames(list.Select(x => ControllerNames.Apply(x, names)).ToList()); }
        else await RestoreNameAsync();
        renameButton.Focus();
    }

    private async Task RestoreNameAsync()
    {
        if (selected is not { } g) return;
        var copy = new Dictionary<string, string>(names); copy.Remove(g.Id); names = copy; services.SaveName(g.Id, null);
        var found = await Task.Run(() => services.Enumerate().Select(x => ControllerNames.Apply(x, names)).ToList()); // the original name comes from the system
        if (!lifetime.IsCancellationRequested) RefreshNames(found);
    }

    private async Task DisconnectAsync()
    {
        if (selected is not { } g || TopLevel.GetTopLevel(this) as Window is not { } window || BluetoothPads.MacOf(g) is null) return;
        if (!await ConfirmDialog.AskAsync(window, L.T("Desligar controle"), L.T($"Desligar {g.Name}? Ele se desconecta do Bluetooth; para voltar a usar, ligue-o de novo (botão central)."), L.T("Desligar"))) { disconnectButton.Focus(); return; }
        disconnectButton.IsEnabled = false; Say(L.T("Desligando…"));
        bool ok = false; try { ok = await services.Disconnect(g, lifetime); } catch (Exception e) when (e is IOException or OperationCanceledException) { }
        disconnectButton.IsEnabled = true;
        Say(ok ? L.T("Controle desligado.") : L.T("Não foi possível desligar: o Bluetooth do sistema não respondeu (precisa do bluetoothctl). Segure o botão central por uns segundos para desligá-lo no próprio controle."));
        disconnectButton.Focus();
    }

    private void SetMode(PageMode m)
    {
        Mode = m;
        motionView.IsVisible = m == PageMode.Motion;
        testView.IsVisible = m == PageMode.Test; emulateView.IsVisible = m == PageMode.Emulate; rumbleView.IsVisible = m == PageMode.Rumble; calibView.IsVisible = m == PageMode.Calibrate;
        foreach (var (k, b) in pills) GamesWindow.PaintTab(b, k == m);
        if (m == PageMode.Calibrate) foreach (var s in sticks) s.Reset();
        if (m == PageMode.Emulate && run is not null) _ = RefreshEmulationAsync(run.Token);
        if (selected is { } g) StartAux(g);
        UpdateSuppress();
    }

    private void UpdateSuppress() => HotkeysSuppressed = run is not null && Mode == PageMode.Test;

    /// <summary>Touchpad reader while a pad with one is selected; motion reader only while the Movimento view is open. Both read-only and tied to the page's run.</summary>
    private void StartAux(GamepadInfo g)
    {
        touchCts?.Cancel(); touchCts = null; motionCts?.Cancel(); motionCts = null;
        if (run is null) return;
        if (g.TouchpadPath is { } tp)
        {
            var c = touchCts = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
            _ = Task.Run(async () =>
            {
                try { await services.ReadTouchpad(tp, t => { latestTouch = t; touchDirty = true; }, c.Token); }
                catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
            });
        }
        if (Mode == PageMode.Motion && g.MotionPath is { } mp)
        {
            var c = motionCts = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
            _ = Task.Run(async () =>
            {
                try { await services.ReadMotion(mp, m => { lock (motionLock) motion.Feed(m); motionDirty = true; }, c.Token); }
                catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
            });
        }
    }

    /// <summary>Pushes one motion sample through the same path as the real sensors (for the UI fixtures, which never open a device).</summary>
    public void FeedMotionForTest(MotionSample m) { lock (motionLock) motion.Feed(m); motionDirty = true; }
    public void FeedTouchForTest(TouchpadState t) { latestTouch = t; touchDirty = true; }
    public string RateText => rateTest.Text ?? "";
    public bool MotionPillVisible => pills[PageMode.Motion].IsVisible;

    private void ShowList()
    {
        bool any = list.Count > 0;
        body.IsVisible = pillRow.IsVisible = any; empty.IsVisible = !any;
        if (!any) errorBox.IsVisible = false;
    }

    /// <summary>Starts reading while the page is on screen, stops when hidden or detached.</summary>
    private void Sync() { if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is { } top && !(top is Window { WindowState: WindowState.Minimized })) Start(); else Stop(); }

    private void Start()
    {
        if (run is not null || lifetime.IsCancellationRequested) return;
        run = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        ui = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) }; ui.Tick += (_, _) => Tick(); ui.Start();
        _ = PollAsync(run.Token);
        UpdateSuppress();
        if (selected is { } g) StartAux(g);
    }

    private void Stop()
    {
        readerCts?.Cancel(); readerCts = null; reading = false;
        touchCts?.Cancel(); touchCts = null; motionCts?.Cancel(); motionCts = null;
        run?.Cancel(); run = null; ui?.Stop(); ui = null; UpdateSuppress();
    }

    /// <summary>Hot-plug: re-enumerates every ~2 s while visible (a cheap /proc read); also restarts a reader that ended.</summary>
    private async Task PollAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var found = (await Task.Run(services.Enumerate, ct)).Select(g => ControllerNames.Apply(g, names)).ToList();
                var facts = await Task.Run(() => found.Select(g => (Info: g, Battery: Safe(() => services.Battery(g)))).ToList(), ct);
                if (ct.IsCancellationRequested) return;
                Apply(found, facts.ToDictionary(f => f.Info.Id, f => f.Battery));
                if (selected is { } sel)
                {
                    var light = await Task.Run(() => Safe(() => services.Light(sel)), ct);
                    if (!ct.IsCancellationRequested) ShowFacts(facts.FirstOrDefault(f => f.Info.Id == sel.Id).Battery, light);
                }
                if (Mode == PageMode.Emulate) await RefreshEmulationAsync(ct);
                await Task.Delay(2000, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private static T? Safe<T>(Func<T?> f) { try { return f(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; } }

    private void Apply(IReadOnlyList<GamepadInfo> found, Dictionary<string, GamepadBattery?> batteries)
    {
        if (!found.Select(g => g.Id).SequenceEqual(list.Select(g => g.Id)) || found.Select(g => g.EventPath).Except(list.Select(g => g.EventPath)).Any())
        {
            list = found; cardList.Children.Clear(); cards.Clear(); cardTitles.Clear();
            foreach (var g in found) { var c = Card(g); cards[g.Id] = c; cardList.Children.Add(c.Card); }
            ShowList();
            var keep = found.FirstOrDefault(g => g.Id == selected?.Id) ?? found.FirstOrDefault();
            if (keep is null) { selected = null; readerCts?.Cancel(); reading = false; latest = null; }
            else Select(keep);
        }
        RefreshNames(found);
        foreach (var (id, c) in cards) { var b = batteries.GetValueOrDefault(id); c.Battery.Text = b?.PercentText is { } p ? L.T($"Bateria {p}%") : ""; c.Battery.IsVisible = c.Battery.Text.Length > 0; }
        if (selected is not null && !reading) StartReader(selected);
    }

    private (Button Card, Border Ring, TextBlock Battery, GamepadInfo Info) Card(GamepadInfo g)
    {
        const double Ring = 3, Gap = 3;
        string safe = LauncherPage.SafeName(g.Id);
        var title = new TextBlock { Name = "CtrlCardName_" + safe, Text = g.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }; cardTitles[g.Id] = title;
        var battery = new TextBlock { Name = "CtrlCardBattery_" + safe, FontSize = 11.5, Foreground = Palette.Muted, IsVisible = false };
        var face = new Border { CornerRadius = new CornerRadius(12), Background = Palette.Card, Padding = new Thickness(14, 12), Child = new StackPanel { Spacing = 3, Children =
        {
            title,
            new TextBlock { Text = BusText(g.Bus) + " · " + FamilyText(g.Family), FontSize = 11.5, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap },
            battery,
        } } };
        var ring = new Border { CornerRadius = new CornerRadius(12 + Ring + Gap), BorderBrush = Palette.Fg, BorderThickness = new Thickness(Ring), Margin = new Thickness(-(Ring + Gap)), Opacity = 0, IsHitTestVisible = false,
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }] };
        var b = new Button { Name = "CtrlCard_" + safe, Padding = new Thickness(0), CornerRadius = new CornerRadius(0), ClipToBounds = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new Grid { Children = { ring, face } } };
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" }) b.Resources[key] = Brushes.Transparent;
        AutomationProperties.SetName(b, $"{g.Name}, {BusText(g.Bus)}");
        bool hover = false, focus = false;
        void Paint() => ring.Opacity = focus || selected?.Id == g.Id ? 1 : hover ? 0.45 : 0;
        b.PointerEntered += (_, _) => { hover = true; Paint(); }; b.PointerExited += (_, _) => { hover = false; Paint(); };
        b.GotFocus += (_, _) => { focus = true; Paint(); }; b.LostFocus += (_, _) => { focus = false; Paint(); };
        b.Tag = (Action)Paint;
        b.Click += (_, _) => Select(g);
        return (b, ring, battery, g);
    }

    private static string BusText(GamepadBus b) => b switch { GamepadBus.Usb => "USB", GamepadBus.Bluetooth => "Bluetooth", _ => L.T("Outra conexão") };
    private static string FamilyText(GamepadFamily f) => f switch { GamepadFamily.Xbox => "Xbox", GamepadFamily.PlayStation => "PlayStation", GamepadFamily.Nintendo => "Nintendo", _ => L.T("Genérico") };

    public void Select(GamepadInfo g)
    {
        selected = g; latest = null; dirty = false; readError = null; errorBox.IsVisible = false; rate.Reset(); latestTouch = null; touchDirty = true;
        lock (motionLock) { motion.Zero(); } pills[PageMode.Motion].IsVisible = g.MotionPath is not null;
        if (Mode == PageMode.Motion && g.MotionPath is null) SetMode(PageMode.Test);
        foreach (var c in cards.Values) if (c.Card.Tag is Action paint) paint();
        selectedName.Text = g.Name; ShowActions(g); drawing.SetPad(g); drawing.SetLight(null); drawing.Apply(GamepadState.Empty); ShowState(GamepadState.Empty);
        foreach (var s in sticks) s.Reset();
        batteryBox.Children.Clear(); lightBox.Children.Clear(); rumbleStatus.Text = "";
        _ = ShowFactsNowAsync(g); // do not wait for the next 2 s poll to fill BATERIA and LUZ (or to say they are not reported)
        motionDrawing.SetPad(g); StartReader(g); StartAux(g);
    }

    private async Task ShowFactsNowAsync(GamepadInfo g)
    {
        var (battery, light) = await Task.Run(() => (Safe(() => services.Battery(g)), Safe(() => services.Light(g))));
        if (selected?.Id == g.Id && !lifetime.IsCancellationRequested) ShowFacts(battery, light);
    }

    private void StartReader(GamepadInfo g)
    {
        if (run is null) return;
        readerCts?.Cancel();
        var cts = readerCts = CancellationTokenSource.CreateLinkedTokenSource(run.Token); reading = true;
        _ = Task.Run(async () =>
        {
            string? why = null;
            try { await services.Read(g, s => { latest = s; dirty = true; rate.Add(s.TimeUs); }, cts.Token); if (!cts.IsCancellationRequested) why = L.T("o controle foi desconectado"); }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            if (why is null || cts.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(readerCts, cts)) return;
                reading = false; readError = why;
                errorText.Text = OperatingSystem.IsWindows() ? L.T($"Não foi possível ler {g.Name}: {why}. Outro programa pode estar usando o controle só para ele (DS4Windows, HidHide): feche-o ou reconecte o controle.")
                    : L.T($"Não foi possível ler {g.Name}: {why}. O Ilmenyx não usa sudo: confira se o seu usuário pode ler {g.EventPath} (regras udev do controle, como as do pacote steam-devices, ou o grupo input).");
                errorBox.IsVisible = true;
            });
        });
    }

    /// <summary>Runs at ~60 Hz while visible: applies the newest state, and feeds the calibration (drift needs time, not events).</summary>
    private void Tick()
    {
        var s = latest;
        if (rateTicks++ % 30 == 0) { string t = ReportRateMeter.Text(rate.Stats(), selected?.Bus ?? GamepadBus.Other); rateTest.Text = t; rateCalib.Text = t; }
        if (touchDirty) { touchDirty = false; drawing.SetTouch(latestTouch); }
        if (s is null) return;
        if (dirty)
        {
            dirty = false;
            if (readError is not null) { readError = null; errorBox.IsVisible = false; }
            drawing.Apply(s); ShowState(s);
            if (Mode == PageMode.Motion) motionDrawing.Apply(s);
        }
        if (motionDirty && Mode == PageMode.Motion) { motionDirty = false; ShowMotion(); }
        if (Mode == PageMode.Calibrate) { sticks[0].Feed(s.LeftX ?? 0, s.LeftY ?? 0, s.AnyButton); sticks[1].Feed(s.RightX ?? 0, s.RightY ?? 0, s.AnyButton); }
    }

    private void ShowState(GamepadState s)
    {
        foreach (var (left, (bar, value)) in triggers) { double v = GamepadView.Trigger(s, left); bar.Value = v; value.Text = $"{(int)Math.Round(v * 100)}%"; }
        var names = drawing.Lit.Where(n => n is not ("LeftStick" or "RightStick")).Select(n => ButtonText(selected?.Family ?? GamepadFamily.Generic, n)).ToList();
        pressed.Text = names.Count == 0 ? L.T("Nenhum botão pressionado") : L.T($"Pressionados: {string.Join(", ", names)}");
    }

    private static string ButtonText(GamepadFamily f, string n)
    {
        if (n is GamepadButtons.South or GamepadButtons.East or GamepadButtons.West or GamepadButtons.North)
            return f == GamepadFamily.PlayStation ? n switch { GamepadButtons.South => "✕", GamepadButtons.East => "○", GamepadButtons.West => "□", _ => "△" } : GamepadView.FaceLabel(f, n);
        return n switch
        {
            GamepadButtons.DPadUp => L.T("Direcional ↑"), GamepadButtons.DPadDown => L.T("Direcional ↓"), GamepadButtons.DPadLeft => L.T("Direcional ←"), GamepadButtons.DPadRight => L.T("Direcional →"),
            GamepadButtons.Select => f == GamepadFamily.PlayStation ? "Create" : "Select", GamepadButtons.Start => f == GamepadFamily.PlayStation ? "Options" : "Start",
            GamepadButtons.Guide => f == GamepadFamily.PlayStation ? "PS" : "Guide", _ => n,
        };
    }

    private void ShowFacts(GamepadBattery? b, GamepadLight? light)
    {
        batteryBox.Children.Clear();
        if (b?.Percent is { } p)
        {
            var ring = new Grid { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, Children = { new RingGauge(p / 100.0, p <= 15 ? Palette.Error : Palette.Success, 64),
                new Viewbox { Width = 40, Height = 22, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Name = "CtrlBatteryPercent", Text = b.PercentText + "%", FontSize = 14, FontWeight = FontWeight.Bold } } } };
            AutomationProperties.SetName(ring, L.T($"Bateria {b.PercentText}%")); batteryBox.Children.Add(ring);
            if (b.Status is { } st) batteryBox.Children.Add(new TextBlock { Text = StatusText(st), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        }
        else batteryBox.Children.Add(new TextBlock { Name = "CtrlBatteryNone", Text = b is null ? L.T("Não informado pelo controle") : L.T("O controle não informa a porcentagem."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        lightBox.Children.Clear();
        if (light is null) { drawing.SetLight(null); lightBox.Children.Add(new TextBlock { Name = "CtrlLightNone", Text = L.T("Não informado pelo controle"), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap }); return; }
        var color = Color.FromRgb((byte)Math.Clamp(light.Red, 0, 255), (byte)Math.Clamp(light.Green, 0, 255), (byte)Math.Clamp(light.Blue, 0, 255));
        drawing.SetLight(light.Known ? color : null);
        if (!light.Known) lightBox.Children.Add(new TextBlock { Name = "CtrlLightUnknown", Text = L.T("O controle não informa a cor atual."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        else lightBox.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
        {
            new Border { Name = "CtrlLightSwatch", Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color), BorderBrush = Palette.Line, BorderThickness = new Thickness(1) },
            new TextBlock { Name = "CtrlLightText", Text = $"RGB {light.Red}, {light.Green}, {light.Blue}", FontFamily = IlmenyxTheme.Mono, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
        } });
        if (!light.CanWrite) { lightBox.Children.Add(new TextBlock { Name = "CtrlLightReadOnly", Text = OperatingSystem.IsWindows() ? L.T("Somente leitura: não dá para gravar na luz deste controle por esta conexão.") : L.T("Somente leitura: seu usuário não pode gravar na luz deste controle."), FontSize = 11.5, Foreground = Palette.Faint, TextWrapping = TextWrapping.Wrap }); return; }
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var (label, r, g, bl) in new[] { (L.T("Azul"), 0, 0, 255), (L.T("Vermelho"), 255, 0, 0), (L.T("Verde"), 0, 255, 0), (L.T("Branco"), 255, 255, 255) })
        {
            var chip = new Button { Name = "BtnLight_" + r + "_" + g + "_" + bl, Content = label, FontSize = 11, Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderBrush = Palette.Line, BorderThickness = new Thickness(1) };
            UiKit.ChipStyle(chip, false); var (rr, gg, bb) = (r, g, bl);
            chip.Click += async (_, _) =>
            {
                if (selected is not { } sel) return;
                bool ok = await Task.Run(() => Safe(() => services.SetLight(sel, rr, gg, bb)));
                rumbleStatus.Text = ok ? "" : OperatingSystem.IsWindows() ? L.T("Não foi possível mudar a luz.") : L.T("Não foi possível mudar a luz (sem permissão de escrita).");
                if (ok) ShowFacts(b, await Task.Run(() => Safe(() => services.Light(sel))));
            };
            chips.Children.Add(chip);
        }
        lightBox.Children.Add(chips);
    }

    private static string StatusText(string s) => s switch { "Charging" => L.T("Carregando"), "Discharging" => L.T("Descarregando"), "Full" => L.T("Cheia"), "Not charging" => L.T("Não está carregando"), _ => s };

    private async Task RumbleAsync()
    {
        if (selected is not { } g || rumbling || run is null) return;
        rumbling = true; rumbleButton.IsEnabled = false; rumbleStatus.Text = L.T("Vibrando…");
        try
        {
            bool ok = await services.Rumble(g, motors.Strong, motors.Weak, 400, run.Token);
            rumbleStatus.Text = ok ? L.T("Pronto.") : OperatingSystem.IsWindows() ? L.T("Este controle não aceitou a vibração.") : L.T("Este controle não aceitou a vibração (ou falta permissão de escrita nele).");
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { rumbleStatus.Text = ""; }
        finally { rumbling = false; rumbleButton.IsEnabled = true; }
    }

    // ---- calibration widget ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Circle with a live dot, a trail of the last samples, the dead-zone ring, circularity and the drift verdict for one stick.</summary>
    private sealed class StickView : StackPanel
    {
        private readonly TrailBuffer trail = new((int)TrailSize);
        private DriftDetector drift = new(0.15, 120);
        private readonly Polyline line = new() { Stroke = Palette.Muted, StrokeThickness = 1.5, StrokeJoin = PenLineJoin.Round };
        private readonly Ellipse dot = new() { Width = 14, Height = 14, Fill = Brushes.Transparent, Stroke = Palette.Fg, StrokeThickness = 2 }, dz = new() { Stroke = Palette.Faint, StrokeThickness = 1, StrokeDashArray = [3, 3] };
        private readonly Ellipse outDot = new() { Width = 10, Height = 10, Fill = Palette.Accent };
        private readonly TextBlock circ, verdict, outText;
        private double dzValue; private string curve = ResponseCurves.Linear;
        public (double X, double Y) Last { get; private set; }
        /// <summary>Where the stick lands after the dead zone and curve (what a corrected virtual pad would send).</summary>
        public (double X, double Y) Output => GamepadMath.ApplyResponse(Last.X, Last.Y, dzValue, curve);
        public string OutputText => outText.Text ?? "";
        public string Curve { set { curve = value; Draw(); } }
        public string VerdictText => verdict.Text ?? "";
        public string CircularityText => circ.Text ?? "";
        public DriftVerdict Verdict => drift.Verdict;

        public StickView(bool left)
        {
            string tag = left ? "L" : "R"; Spacing = 6;
            Name = "CtrlStick_" + tag; HorizontalAlignment = HorizontalAlignment.Center;
            circ = new TextBlock { Name = "CtrlCirc_" + tag, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            verdict = new TextBlock { Name = "CtrlDrift_" + tag, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            outText = new TextBlock { Name = "CtrlOutText_" + tag, FontSize = 12, Foreground = Palette.Muted, TextAlignment = TextAlignment.Center, FontFamily = IlmenyxTheme.Mono };
            var c = new Canvas { Width = Pad, Height = Pad };
            c.Children.Add(new Ellipse { Width = Pad, Height = Pad, Fill = Palette.Panel, Stroke = Palette.Line, StrokeThickness = 1.5 });
            c.Children.Add(new Line { StartPoint = new Point(Pad / 2, 4), EndPoint = new Point(Pad / 2, Pad - 4), Stroke = Palette.Line, StrokeThickness = 1 });
            c.Children.Add(new Line { StartPoint = new Point(4, Pad / 2), EndPoint = new Point(Pad - 4, Pad / 2), Stroke = Palette.Line, StrokeThickness = 1 });
            c.Children.Add(dz); c.Children.Add(line); c.Children.Add(dot); c.Children.Add(outDot);
            AutomationProperties.SetName(c, left ? L.T("Analógico esquerdo") : L.T("Analógico direito"));
            Children.Add(new TextBlock { Text = left ? L.T("ANALÓGICO ESQUERDO") : L.T("ANALÓGICO DIREITO"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Faint, HorizontalAlignment = HorizontalAlignment.Center, LetterSpacing = 0.6 });
            Children.Add(c); Children.Add(outText); Children.Add(circ); Children.Add(verdict);
            Deadzone = 0.1; Reset();
        }

        public double Deadzone { set { dzValue = value; Draw(); double d = Pad / 2 * value * 2; dz.Width = dz.Height = d; Canvas.SetLeft(dz, Pad / 2 - d / 2); Canvas.SetTop(dz, Pad / 2 - d / 2); } }

        public void Reset() { trail.Clear(); drift = new DriftDetector(0.15, 120); Last = (0, 0); Draw(); }

        public void Feed(double x, double y, bool anyButton)
        {
            Last = (x, y); trail.Add(x, y); drift.Feed(x, y, anyButton); Draw();
        }

        private void Draw()
        {
            const double R = Pad / 2 - 8;
            var pts = trail.Snapshot();
            line.Points = pts.Select(p => new Point(Pad / 2 + p.X * R, Pad / 2 + p.Y * R)).ToList();
            Canvas.SetLeft(dot, Pad / 2 + Last.X * R - 7); Canvas.SetTop(dot, Pad / 2 + Last.Y * R - 7);
            var o = Output; Canvas.SetLeft(outDot, Pad / 2 + o.X * R - 5); Canvas.SetTop(outDot, Pad / 2 + o.Y * R - 5);
            string fx = o.X.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture), fy = o.Y.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
            outText.Text = L.T($"Saída: {fx}, {fy}");
            circ.Text = GamepadMath.Circularity(pts) is { } c ? L.T($"Circularidade: {(int)Math.Round(c * 100)}%") : L.T("Circularidade: gire o analógico");
            var v = drift.Verdict;
            verdict.Text = GamepadView.DriftText(v) + (v != DriftVerdict.None ? L.T($" ({(int)Math.Round(drift.OffsetMagnitude * 100)}%)") : "");
            verdict.Foreground = v == DriftVerdict.Drift ? Palette.Error : v == DriftVerdict.Possible ? Palette.Warn : Palette.Success;
        }
    }
}
