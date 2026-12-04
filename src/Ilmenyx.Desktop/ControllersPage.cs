// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// "Controles": test, vibration and stick calibration of connected gamepads (read-only evdev; rumble only on click). Method: docs/controles.md.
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

    public static ControllersServices Real()
    {
        if (!OperatingSystem.IsLinux()) return new(() => [], (_, _, _) => Task.CompletedTask, (_, _, _, _, _) => Task.FromResult(false), _ => null, _ => null, (_, _, _, _) => false);
        var fs = new GamepadFs();
        return new(() => LinuxGamepads.Enumerate(fs), LinuxGamepads.RunAsync, LinuxGamepads.RumbleAsync, g => LinuxGamepads.ReadBattery(fs, g), g => LinuxGamepads.ReadLight(fs, g), (g, r, gr, b) => LinuxGamepads.SetLight(fs, g, r, gr, b))
        { UinputAccess = UinputGamepad.HasAccess, MarkedGames = Marked, ActivePads = () => ControllerEmulation.ActivePads };
    }

    private static IReadOnlyList<MarkedGame> Marked()
    {
        var s = IlmenyxSettings.Load(IlmenyxSettings.DefaultPath());
        return s.GameProfiles.Where(kv => ControllerEmulationModel.Identity(kv.Value.EmulateAs) is not null).Select(kv =>
        {
            int i = kv.Key.IndexOf(':'); string store = i < 0 ? "" : kv.Key[..i], id = i < 0 ? kv.Key : kv.Key[(i + 1)..];
            string name = store == "Manual" ? s.CustomGames.FirstOrDefault(c => c.Exe == id) is { Name.Length: > 0 } c ? c.Name : System.IO.Path.GetFileNameWithoutExtension(id) : id;
            return new MarkedGame(name, kv.Value.EmulateAs!, store == "Steam");
        }).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

public sealed record MarkedGame(string Name, string Mode, bool Steam);

/// <summary>Generic vector pad (no brand art). Parts light up from <see cref="GamepadState"/>; the family only changes the layout and the face-button glyphs.</summary>
public sealed class ControllerDrawing : Canvas
{
    private const double W = 360, H = 240, StickR = 26, KnobR = 12;
    private readonly Dictionary<string, Action<bool>> paint = [];
    private Ellipse? leftKnob, rightKnob; private Rectangle? l2Fill, r2Fill;
    private Point leftC, rightC;
    private GamepadFamily family;

    public IReadOnlySet<string> Lit { get; private set; } = new HashSet<string>();
    public (double X, double Y) Left { get; private set; }
    public (double X, double Y) Right { get; private set; }
    public GamepadFamily Family => family;

    public ControllerDrawing(GamepadFamily f) { Name = "CtrlDrawing"; Width = W; Height = H; Build(f); }

    public void SetFamily(GamepadFamily f) { if (f != family) Build(f); }

    private T Add<T>(T c, double x, double y) where T : Control { SetLeft(c, x); SetTop(c, y); Children.Add(c); return c; }

    private void Part<T>(string name, T s, double x, double y, Action<T, bool>? extra = null) where T : Shape
    {
        s.StrokeThickness = 1.5; s.Stroke = Palette.Line; s.Fill = Palette.Hover; Add(s, x, y);
        paint[name] = on => { s.Fill = on ? Palette.Fg : Palette.Hover; extra?.Invoke(s, on); };
    }

    private static Path Glyph(string data) => new() { Data = Geometry.Parse(data), Stroke = Palette.Muted, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private void Build(GamepadFamily f)
    {
        family = f; Children.Clear(); paint.Clear();
        Add(new Path { Data = Geometry.Parse("M80,40 C45,40 22,95 12,160 C6,205 28,224 54,216 C80,208 90,172 118,163 L242,163 C270,172 280,208 306,216 C332,224 354,205 348,160 C338,95 315,40 280,40 Z"), Fill = Palette.Panel, Stroke = Palette.Line, StrokeThickness = 2 }, 0, 0);
        // Triggers (L2/R2): outline plus a fill that grows with the analog value; bumpers (L1/R1) in front of the body edge.
        foreach (bool left in new[] { true, false })
        {
            double x = left ? 66 : 240;
            Add(new Rectangle { Width = 54, Height = 24, RadiusX = 6, RadiusY = 6, Fill = Palette.Hover, Stroke = Palette.Line, StrokeThickness = 1.5 }, x, 2);
            var fill = Add(new Rectangle { Width = 54, Height = 0, RadiusX = 6, RadiusY = 6, Fill = Palette.Fg }, x, 26);
            if (left) l2Fill = fill; else r2Fill = fill;
            Part(left ? "L1" : "R1", new Rectangle { Width = 66, Height = 13, RadiusX = 6, RadiusY = 6 }, left ? 60 : 234, 31);
        }
        bool xbox = f != GamepadFamily.PlayStation;
        Point ls = xbox ? new(96, 100) : new(140, 158), rs = new(222, 158), dp = xbox ? new(138, 158) : new(96, 100), face = new(266, 100);
        leftC = ls; rightC = rs;
        // Center buttons.
        Part(GamepadButtons.Select, new Ellipse { Width = 16, Height = 10 }, 150, 80);
        Part(GamepadButtons.Start, new Ellipse { Width = 16, Height = 10 }, 194, 80);
        Part(GamepadButtons.Guide, new Ellipse { Width = 20, Height = 20 }, 170, 52);
        // D-pad.
        Add(new Rectangle { Width = 16, Height = 16, Fill = Palette.Hover }, dp.X - 8, dp.Y - 8);
        Part(GamepadButtons.DPadUp, new Rectangle { Width = 16, Height = 20, RadiusX = 3, RadiusY = 3 }, dp.X - 8, dp.Y - 26);
        Part(GamepadButtons.DPadDown, new Rectangle { Width = 16, Height = 20, RadiusX = 3, RadiusY = 3 }, dp.X - 8, dp.Y + 6);
        Part(GamepadButtons.DPadLeft, new Rectangle { Width = 20, Height = 16, RadiusX = 3, RadiusY = 3 }, dp.X - 26, dp.Y - 8);
        Part(GamepadButtons.DPadRight, new Rectangle { Width = 20, Height = 16, RadiusX = 3, RadiusY = 3 }, dp.X + 6, dp.Y - 8);
        // Face buttons: letters (Xbox, Nintendo, generic) or drawn shapes (PlayStation).
        foreach (var (name, dx, dy) in new[] { (GamepadButtons.South, 0, 24), (GamepadButtons.East, 24, 0), (GamepadButtons.West, -24, 0), (GamepadButtons.North, 0, -24) })
        {
            double cx = face.X + dx, cy = face.Y + dy;
            Control glyph; Action<bool> tint;
            if (f == GamepadFamily.PlayStation)
            {
                Shape g = name switch
                {
                    GamepadButtons.South => Glyph($"M{F(cx - 5)},{F(cy - 5)} L{F(cx + 5)},{F(cy + 5)} M{F(cx + 5)},{F(cy - 5)} L{F(cx - 5)},{F(cy + 5)}"),
                    GamepadButtons.East => new Ellipse { Width = 12, Height = 12, Stroke = Palette.Muted, StrokeThickness = 2, IsHitTestVisible = false },
                    GamepadButtons.West => new Rectangle { Width = 11, Height = 11, Stroke = Palette.Muted, StrokeThickness = 2, IsHitTestVisible = false },
                    _ => Glyph($"M{F(cx)},{F(cy - 6)} L{F(cx + 6)},{F(cy + 4)} L{F(cx - 6)},{F(cy + 4)} Z"),
                };
                glyph = g; tint = on => g.Stroke = on ? Palette.OnFg : Palette.Muted;
                if (g is Ellipse or Rectangle) { Part(name, new Ellipse { Width = 26, Height = 26 }, cx - 13, cy - 13); SetLeft(g, cx - g.Width / 2); SetTop(g, cy - g.Height / 2); Children.Add(g); }
                else { Part(name, new Ellipse { Width = 26, Height = 26 }, cx - 13, cy - 13); Children.Add(g); }
            }
            else
            {
                var t = new TextBlock { Text = GamepadView.FaceLabel(f, name), Width = 26, TextAlignment = TextAlignment.Center, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Palette.Muted, IsHitTestVisible = false };
                glyph = t; tint = on => t.Foreground = on ? Palette.OnFg : Palette.Muted;
                Part(name, new Ellipse { Width = 26, Height = 26 }, cx - 13, cy - 13); Add(t, cx - 13, cy - 9);
            }
            var basePaint = paint[name]; paint[name] = on => { basePaint(on); tint(on); };
        }
        // Sticks: base lit by L3/R3 (click), knob follows the axes and lights when off center.
        foreach (bool left in new[] { true, false })
        {
            var c = left ? ls : rs;
            Part(left ? GamepadButtons.L3 : GamepadButtons.R3, new Ellipse { Width = StickR * 2, Height = StickR * 2 }, c.X - StickR, c.Y - StickR);
            var knob = Add(new Ellipse { Width = KnobR * 2, Height = KnobR * 2, Fill = Palette.Muted, Stroke = Palette.Line, StrokeThickness = 1.5 }, c.X - KnobR, c.Y - KnobR);
            if (left) leftKnob = knob; else rightKnob = knob;
            paint[left ? "LeftStick" : "RightStick"] = on => knob.Fill = on ? Palette.Fg : Palette.Muted;
        }
        Apply(GamepadState.Empty);
    }

    public void Apply(GamepadState s)
    {
        Lit = GamepadView.Lit(s);
        foreach (var (name, p) in paint) p(Lit.Contains(name));
        Left = (Math.Clamp(s.LeftX ?? 0, -1, 1), Math.Clamp(s.LeftY ?? 0, -1, 1)); Right = (Math.Clamp(s.RightX ?? 0, -1, 1), Math.Clamp(s.RightY ?? 0, -1, 1));
        Move(leftKnob, leftC, Left); Move(rightKnob, rightC, Right);
        foreach (var (fill, left) in new[] { (l2Fill, true), (r2Fill, false) })
        {
            if (fill is null) continue;
            double v = GamepadView.Trigger(s, left); fill.IsVisible = v > 0.01; fill.Height = 24 * v; SetTop(fill, 26 - 24 * v); // a zero-height rounded rect still draws slivers
        }
    }

    private static void Move(Ellipse? knob, Point c, (double X, double Y) v) { if (knob is null) return; SetLeft(knob, c.X - KnobR + v.X * (StickR - KnobR)); SetTop(knob, c.Y - KnobR + v.Y * (StickR - KnobR)); }
}

public sealed class ControllersPage : StackPanel
{
    public enum PageMode { Test, Emulate, Rumble, Calibrate }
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
    private readonly Panel testView = new(), emulateView = new(), rumbleView = new(), calibView = new();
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
    private (ushort Strong, ushort Weak) motors = (0xA000, 0xA000);

    private IReadOnlyList<GamepadInfo> list = [];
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
        this.services = services; this.lifetime = lifetime;
        Children.Add(UiKit.PageHeader(L.T("Controles"), L.T("Teste botões, analógicos e vibração dos controles ligados a este PC. Só leitura: nada é alterado sem o seu clique.")));

        var pillPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Name = "CtrlPills" };
        AutomationProperties.SetName(pillPanel, L.T("Modo de exibição"));
        foreach (var (mode, label) in new[] { (PageMode.Test, L.T("Testar")), (PageMode.Emulate, L.T("Emular")), (PageMode.Rumble, L.T("Vibração")), (PageMode.Calibrate, L.T("Calibrar")) })
        {
            var b = new Button { Name = "CtrlPill_" + mode.ToString().ToLowerInvariant(), Content = label, FontSize = 13, FontWeight = FontWeight.Medium, Padding = new Thickness(15, 7), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderThickness = new Thickness(0), FocusAdorner = RoundFocus() };
            AutomationProperties.SetName(b, label); var m = mode; b.Click += (_, _) => SetMode(m);
            pills[mode] = b; pillPanel.Children.Add(b);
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
        var center = new Panel { Children = { testView, emulateView, rumbleView, calibView } };
        BuildTest(); BuildEmulate(); BuildRumble(); BuildCalibrate();
        var right = BuildRight();
        body.Children.Add(cardList); body.Children.Add(center); body.Children.Add(right);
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
        var items = panel.Children.OfType<Button>().ToList(); int i = items.FindIndex(b => ReferenceEquals(b, f) || f.GetVisualAncestors().Contains(b));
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
        testView.Children.Add(UiKit.Card(new StackPanel { Spacing = 6, Children = { view, pressed } }));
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
            new TextBlock { Text = L.T("Na Steam, use o Steam Input: o ambiente dos jogos da Steam não passa pelo Ilmenyx, então a emulação não vale para eles. Controles que já são Xbox não são emulados."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap },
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
            emuGames.Children.Add(new TextBlock { Text = $"{g.Name} · {ControllerEmulationModel.Identity(g.Mode)?.Label}" + (g.Steam ? L.T(" (Steam: use o Steam Input)") : ""), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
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
            new TextBlock { Text = L.T("Se o controle não vibrar, ele pode não ter motores ou o seu usuário pode não ter permissão de escrita nele. O Ilmenyx não usa sudo."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap },
        } }));
    }

    private void BuildCalibrate()
    {
        deadzone.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) { UpdateDeadzoneText(); foreach (var s in sticks) s.Deadzone = deadzone.Value; } };
        AutomationProperties.SetName(deadzone, L.T("Zona morta (referência visual)"));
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
        calibView.Children.Add(UiKit.Card(new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = L.T("Solte os analógicos e todos os botões para medir a deriva. Gire cada analógico em círculo, devagar, para medir a circularidade."), TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            sticksGrid,
            new StackPanel { Spacing = 4, Children = { deadzoneText, deadzone, new TextBlock { Text = L.T("A zona morta é só uma referência visual por enquanto: não altera o controle."), Foreground = Palette.Faint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } } },
            new WrapPanel { Children = { reset } },
        } }));
    }

    private void UpdateDeadzoneText() => deadzoneText.Text = L.T($"Zona morta: {(int)Math.Round(deadzone.Value * 100)}%");

    private Control BuildRight()
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(selectedName);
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

    private void SetMode(PageMode m)
    {
        Mode = m;
        testView.IsVisible = m == PageMode.Test; emulateView.IsVisible = m == PageMode.Emulate; rumbleView.IsVisible = m == PageMode.Rumble; calibView.IsVisible = m == PageMode.Calibrate;
        foreach (var (k, b) in pills) GamesWindow.PaintTab(b, k == m);
        if (m == PageMode.Calibrate) foreach (var s in sticks) s.Reset();
        if (m == PageMode.Emulate && run is not null) _ = RefreshEmulationAsync(run.Token);
    }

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
    }

    private void Stop()
    {
        readerCts?.Cancel(); readerCts = null; reading = false;
        run?.Cancel(); run = null; ui?.Stop(); ui = null;
    }

    /// <summary>Hot-plug: re-enumerates every ~2 s while visible (a cheap /proc read); also restarts a reader that ended.</summary>
    private async Task PollAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var found = await Task.Run(services.Enumerate, ct);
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
            list = found; cardList.Children.Clear(); cards.Clear();
            foreach (var g in found) { var c = Card(g); cards[g.Id] = c; cardList.Children.Add(c.Card); }
            ShowList();
            var keep = found.FirstOrDefault(g => g.Id == selected?.Id) ?? found.FirstOrDefault();
            if (keep is null) { selected = null; readerCts?.Cancel(); reading = false; latest = null; }
            else Select(keep);
        }
        foreach (var (id, c) in cards) { var b = batteries.GetValueOrDefault(id); c.Battery.Text = b?.Percent is { } p ? L.T($"Bateria {p}%") : ""; c.Battery.IsVisible = c.Battery.Text.Length > 0; }
        if (selected is not null && !reading) StartReader(selected);
    }

    private (Button Card, Border Ring, TextBlock Battery, GamepadInfo Info) Card(GamepadInfo g)
    {
        const double Ring = 3, Gap = 3;
        string safe = LauncherPage.SafeName(g.Id);
        var battery = new TextBlock { Name = "CtrlCardBattery_" + safe, FontSize = 11.5, Foreground = Palette.Muted, IsVisible = false };
        var face = new Border { CornerRadius = new CornerRadius(12), Background = Palette.Card, Padding = new Thickness(14, 12), Child = new StackPanel { Spacing = 3, Children =
        {
            new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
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
        selected = g; latest = null; dirty = false; readError = null; errorBox.IsVisible = false;
        foreach (var c in cards.Values) if (c.Card.Tag is Action paint) paint();
        selectedName.Text = g.Name; drawing.SetFamily(g.Family); drawing.Apply(GamepadState.Empty); ShowState(GamepadState.Empty);
        foreach (var s in sticks) s.Reset();
        batteryBox.Children.Clear(); lightBox.Children.Clear(); rumbleStatus.Text = "";
        StartReader(g);
    }

    private void StartReader(GamepadInfo g)
    {
        if (run is null) return;
        readerCts?.Cancel();
        var cts = readerCts = CancellationTokenSource.CreateLinkedTokenSource(run.Token); reading = true;
        _ = Task.Run(async () =>
        {
            string? why = null;
            try { await services.Read(g, s => { latest = s; dirty = true; }, cts.Token); if (!cts.IsCancellationRequested) why = L.T("o controle foi desconectado"); }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            if (why is null || cts.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(readerCts, cts)) return;
                reading = false; readError = why;
                errorText.Text = L.T($"Não foi possível ler {g.Name}: {why}. O Ilmenyx não usa sudo: confira se o seu usuário pode ler {g.EventPath} (regras udev do controle, como as do pacote steam-devices, ou o grupo input).");
                errorBox.IsVisible = true;
            });
        });
    }

    /// <summary>Runs at ~60 Hz while visible: applies the newest state, and feeds the calibration (drift needs time, not events).</summary>
    private void Tick()
    {
        var s = latest;
        if (s is null) return;
        if (dirty)
        {
            dirty = false;
            if (readError is not null) { readError = null; errorBox.IsVisible = false; }
            drawing.Apply(s); ShowState(s);
        }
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
                new Viewbox { Width = 40, Height = 22, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Name = "CtrlBatteryPercent", Text = p + "%", FontSize = 14, FontWeight = FontWeight.Bold } } } };
            AutomationProperties.SetName(ring, L.T($"Bateria {p}%")); batteryBox.Children.Add(ring);
            if (b.Status is { } st) batteryBox.Children.Add(new TextBlock { Text = StatusText(st), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        }
        else batteryBox.Children.Add(new TextBlock { Name = "CtrlBatteryNone", Text = b is null ? L.T("Sem bateria informada (controle com fio ou sem leitura).") : L.T("O controle não informa a porcentagem."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        lightBox.Children.Clear();
        if (light is null) { lightBox.Children.Add(new TextBlock { Name = "CtrlLightNone", Text = L.T("Sem luz programável."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap }); return; }
        var color = Color.FromRgb((byte)Math.Clamp(light.Red, 0, 255), (byte)Math.Clamp(light.Green, 0, 255), (byte)Math.Clamp(light.Blue, 0, 255));
        lightBox.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
        {
            new Border { Name = "CtrlLightSwatch", Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color), BorderBrush = Palette.Line, BorderThickness = new Thickness(1) },
            new TextBlock { Name = "CtrlLightText", Text = $"RGB {light.Red}, {light.Green}, {light.Blue}", FontFamily = IlmenyxTheme.Mono, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
        } });
        if (!light.CanWrite) { lightBox.Children.Add(new TextBlock { Name = "CtrlLightReadOnly", Text = L.T("Somente leitura: seu usuário não pode gravar na luz deste controle."), FontSize = 11.5, Foreground = Palette.Faint, TextWrapping = TextWrapping.Wrap }); return; }
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var (label, r, g, bl) in new[] { (L.T("Azul"), 0, 0, 255), (L.T("Vermelho"), 255, 0, 0), (L.T("Verde"), 0, 255, 0), (L.T("Branco"), 255, 255, 255) })
        {
            var chip = new Button { Name = "BtnLight_" + r + "_" + g + "_" + bl, Content = label, FontSize = 11, Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), BorderBrush = Palette.Line, BorderThickness = new Thickness(1) };
            UiKit.ChipStyle(chip, false); var (rr, gg, bb) = (r, g, bl);
            chip.Click += async (_, _) =>
            {
                if (selected is not { } sel) return;
                bool ok = await Task.Run(() => Safe(() => services.SetLight(sel, rr, gg, bb)));
                rumbleStatus.Text = ok ? "" : L.T("Não foi possível mudar a luz (sem permissão de escrita).");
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
            rumbleStatus.Text = ok ? L.T("Pronto.") : L.T("Este controle não aceitou a vibração (ou falta permissão de escrita nele).");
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
        private readonly Ellipse dot = new() { Width = 14, Height = 14, Fill = Palette.Fg }, dz = new() { Stroke = Palette.Faint, StrokeThickness = 1, StrokeDashArray = [3, 3] };
        private readonly TextBlock circ, verdict;
        public (double X, double Y) Last { get; private set; }
        public string VerdictText => verdict.Text ?? "";
        public string CircularityText => circ.Text ?? "";
        public DriftVerdict Verdict => drift.Verdict;

        public StickView(bool left)
        {
            string tag = left ? "L" : "R"; Spacing = 6;
            Name = "CtrlStick_" + tag; HorizontalAlignment = HorizontalAlignment.Center;
            circ = new TextBlock { Name = "CtrlCirc_" + tag, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            verdict = new TextBlock { Name = "CtrlDrift_" + tag, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var c = new Canvas { Width = Pad, Height = Pad };
            c.Children.Add(new Ellipse { Width = Pad, Height = Pad, Fill = Palette.Panel, Stroke = Palette.Line, StrokeThickness = 1.5 });
            c.Children.Add(new Line { StartPoint = new Point(Pad / 2, 4), EndPoint = new Point(Pad / 2, Pad - 4), Stroke = Palette.Line, StrokeThickness = 1 });
            c.Children.Add(new Line { StartPoint = new Point(4, Pad / 2), EndPoint = new Point(Pad - 4, Pad / 2), Stroke = Palette.Line, StrokeThickness = 1 });
            c.Children.Add(dz); c.Children.Add(line); c.Children.Add(dot);
            AutomationProperties.SetName(c, left ? L.T("Analógico esquerdo") : L.T("Analógico direito"));
            Children.Add(new TextBlock { Text = left ? L.T("ANALÓGICO ESQUERDO") : L.T("ANALÓGICO DIREITO"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Faint, HorizontalAlignment = HorizontalAlignment.Center, LetterSpacing = 0.6 });
            Children.Add(c); Children.Add(circ); Children.Add(verdict);
            Deadzone = 0.1; Reset();
        }

        public double Deadzone { set { double d = Pad / 2 * value * 2; dz.Width = dz.Height = d; Canvas.SetLeft(dz, Pad / 2 - d / 2); Canvas.SetTop(dz, Pad / 2 - d / 2); } }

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
            circ.Text = GamepadMath.Circularity(pts) is { } c ? L.T($"Circularidade: {(int)Math.Round(c * 100)}%") : L.T("Circularidade: gire o analógico");
            var v = drift.Verdict;
            verdict.Text = GamepadView.DriftText(v) + (v != DriftVerdict.None ? L.T($" ({(int)Math.Round(drift.OffsetMagnitude * 100)}%)") : "");
            verdict.Foreground = v == DriftVerdict.Drift ? Palette.Error : v == DriftVerdict.Possible ? Palette.Warn : Palette.Success;
        }
    }
}
