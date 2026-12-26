// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

/// <summary>
/// The panel the controller hotkey opens over the game (Windows): it darkens the whole monitor and shows the session, the volume, the achievements and "Fechar jogo".
/// A normal window above the game, so nothing is injected and the game is neither paused nor suspended: it keeps running, and it may still read the pad.
/// It takes the focus and gives it back to the game; when Windows refuses the focus, the pad still drives it. A game in exclusive fullscreen may cover it.
/// Drawn for a height of 1080 and scaled; always in the dark colours, since it sits on the game and not on Ilmenyx.
/// </summary>
public sealed class GamePanelWindow : Window
{
    /// <summary>True while the panel is on screen: "controller as keyboard and mouse" stops typing into the game meanwhile.</summary>
    public static bool IsOpen => open;
    private static volatile bool open;

    private static readonly IBrush Fg = Palette.Fixed(Palette.Fg), Muted = Palette.Fixed(Palette.Muted), OnFg = Palette.Fixed(Palette.OnFg), MutedOnFg = Palette.Fixed(Palette.Muted, light: true),
        Red = Palette.Fixed(Palette.Error), RedOnFg = Palette.Fixed(Palette.Error, light: true), Gold = Palette.Fixed(Palette.Warn), Surface = Palette.Fixed(Palette.Hover),
        Track = Palette.Fixed(Palette.Fg, opacity: 0.16), TrackOnFg = Palette.Fixed(Palette.OnFg, opacity: 0.18);

    private sealed record Row(string Id, Button Button, bool Selectable, bool Danger, Path? Icon, TextBlock Title, TextBlock? Sub, Border? Track, Border? Fill);

    private readonly GamePanelInfo info; private readonly GamepadInfo? pad;
    private readonly Func<Func<string, string, string, Task<bool?>>?, Task> closeGame;
    private readonly Action bringIlmenyx; private readonly Action? goSofa;
    private readonly CancellationTokenSource life = new();
    private readonly StackPanel menu = new() { Name = "PanelMenu" }, left = new() { Name = "PanelInfo" }, hints = new() { Name = "PanelHints", Orientation = Orientation.Horizontal, Spacing = 40, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(150, 0, 0, 36) };
    private readonly Grid listHost = new() { Name = "PanelAchievements", IsVisible = false, RowDefinitions = new("Auto,Auto,Auto,*"), Margin = new Thickness(0, 0, 0, 96) };
    private readonly ScrollViewer listScroll = new() { Name = "PanelAchievementScroll", HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Focusable = false };
    private readonly TextBlock clock = Text("", 64, FontWeight.Bold);
    private readonly LayoutTransformControl scaler = new();
    private readonly Grid canvas = new();
    private readonly List<Row> rows = [];
    private int selected;
    private (int Percent, bool Muted)? volume; private int? battery; private AchievementView? achievements;
    private GamepadFamily? family; // whose button names the hints use; null = the keyboard
    private TaskCompletionSource<bool?>? force; private Action? back; // set while a question is on screen
    private bool closingGame, giveBack = true, leaving; private nint game; private Point? pointer;

    /// <summary>Windows' main volume; replaceable so fixtures never touch the real one.</summary>
    public Func<(int Percent, bool Muted)?> ReadVolume { get; init; } = WindowsVolume.Read;
    public Action<int> SetVolume { get; init; } = WindowsVolume.Set;

    public GamePanelWindow(GamePanelInfo info, ControllersServices pads, GamepadInfo? pad, Func<Func<string, string, string, Task<bool?>>?, Task> closeGame, Action bringIlmenyx, Action? goSofa)
    {
        (this.info, this.pad, this.closeGame, this.bringIlmenyx, this.goSofa) = (info, pad, closeGame, bringIlmenyx, goSofa); family = pad?.Family;
        Icon = AppIcon.Window; Title = "Ilmenyx Controller"; WindowDecorations = WindowDecorations.None; Topmost = true; ShowInTaskbar = false; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; TransparencyBackgroundFallback = Palette.Fixed(Palette.Bg);
        AutomationProperties.SetName(this, L.T($"Painel do jogo {info.Game.Name}"));

        clock.Name = "PanelClock"; clock.HorizontalAlignment = HorizontalAlignment.Right; clock.Margin = new Thickness(0, 0, 26, 40); clock.FontFeatures = FontFeatureCollection.Parse("tnum");
        AutomationProperties.SetName(clock, L.T("Hora"));
        var right = new StackPanel { Children = { clock, menu } };
        var columns = new Grid { ColumnDefinitions = new("*,680"), ColumnSpacing = 60, Margin = new Thickness(150, 150, 150, 0), Children = { left, listHost, right } };
        Grid.SetColumn(right, 1);
        canvas.MaxWidth = 1920; canvas.Children.Add(columns); canvas.Children.Add(hints); // ultrawide: the two sides stay close enough to read together
        scaler.Child = canvas;
        var root = new Grid { Name = "PanelRoot", Background = Palette.Fixed(Palette.Bg, opacity: 0.86), Children = { scaler }, Opacity = 0, Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }] };
        Content = root; TextOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias); // ClearType leaves coloured edges over the game
        root.SizeChanged += (_, e) => Fit(e.NewSize);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Deactivated += async (_, _) => { await Task.Delay(150); if (!IsActive && !leaving) { giveBack = false; Close(); } }; // the user went to another window: it must not stay over it
        Opened += (_, _) =>
        {
            root.Opacity = 1; Refresh(); ShowMenu();
            _ = Task.Run(() => ReadPadsAsync(pads, life.Token));
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh()); timer.Start(); life.Token.Register(timer.Stop);
        };
        RunningGames.Changed += OnRunningChanged;
    }

    /// <summary>Shows the panel over the monitor of the game's window (0: the main monitor) and takes the focus.</summary>
    public void OpenOver(nint gameWindow, CancellationToken appLife)
    {
        game = gameWindow;
        if (WindowsGameFocus.MonitorOf(gameWindow) is { } m)
        {
            Position = new PixelPoint(m.X, m.Y);
            void Size(double scaling) { Width = m.Width / scaling; Height = m.Height / scaling; }
            Size(Screens.ScreenFromPoint(new PixelPoint(m.X + m.Width / 2, m.Y + m.Height / 2))?.Scaling ?? 1);
            Opened += (_, _) => { Position = new PixelPoint(m.X, m.Y); Size(RenderScaling); };
        }
        Show();
        if (TryGetPlatformHandle() is { } h) WindowsGameFocus.Take(h.Handle);
        var ending = appLife.Register(() => Dispatcher.UIThread.Post(Close)); Closed += (_, _) => ending.Dispose();
    }

    public override void Show() { open = true; base.Show(); }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!leaving && giveBack) { leaving = true; if (OperatingSystem.IsWindows()) WindowsGameFocus.GiveBack(game); } // before the window goes: Windows only lets whoever has the focus hand it over
        leaving = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        open = false; RunningGames.Changed -= OnRunningChanged; life.Cancel(); force?.TrySetResult(false);
        base.OnClosed(e);
    }

    private void OnRunningChanged()
    {
        if (leaving || RunningGames.Contains(info.Game.Key)) return;
        giveBack = false;
        if (closingGame) bringIlmenyx(); // closed from here: back to the library, as the user expects
        Close();
    }

    private void Fit(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        double s = Math.Min(size.Height / 1080, size.Width / 1680); // the second only matters below 14:9, where the two columns would not fit
        scaler.LayoutTransform = new ScaleTransform(s, s); canvas.Width = Math.Min(size.Width / s, canvas.MaxWidth); canvas.Height = size.Height / s;
    }

    // ---- what is known about the game ----------------------------------------------------------------------------------------------------------------

    public void SetBattery(int percent) { battery = percent; if (force is null && back is null) ShowMenu(); }
    public void SetAchievements(AchievementView view) { achievements = view; Refresh(); if (force is null && back is null) ShowMenu(); }

    /// <summary>Once a second: the clock, the session and the volume, which other programs and the keyboard change too.</summary>
    private void Refresh()
    {
        clock.Text = MinuteClock.Text(DateTime.Now, CultureInfo.GetCultureInfo(L.Current));
        var now = ReadVolume(); bool appeared = now is null != volume is null; volume = now;
        if (appeared && rows.Count > 0 && force is null && back is null) ShowMenu(); else PaintVolume();
        BuildInfo();
    }

    private string infoShown = "";
    private void BuildInfo()
    {
        double session = info.Since is { } since ? Math.Max(0, (DateTimeOffset.UtcNow - since).TotalSeconds) : 0, total = info.PlayedSeconds + session;
        var last = achievements?.Unlocks.Values.Where(u => u.At is not null).MaxBy(u => u.At);
        string? lastName = last is null ? null : achievements!.Defs.FirstOrDefault(d => d.Id == last.Id)?.Name, ago = last is null ? null : GamePanel.Ago(last.At!.Value, DateTimeOffset.UtcNow);
        var stats = new List<(string Name, string Value, string Label)>();
        if (info.Since is not null) stats.Add(("PanelSession", session < 60 ? L.T("menos de 1 min") : LauncherPage.PlayTimeText(session), L.T("nesta sessão")));
        if (info.PlayedSeconds >= 60) stats.Add(("PanelTotal", total >= 36000 ? L.T($"{(int)(total / 3600)} h") : LauncherPage.PlayTimeText(total), L.T("no total")));
        if (achievements is { } a) stats.Add(("PanelCount", L.T($"{a.Unlocked} de {a.Defs.Count}"), L.T("conquistas")));
        string all = string.Join('|', stats) + lastName + ago;
        if (all == infoShown) return; // rebuilt only when a text changes
        infoShown = all; left.Children.Clear();

        if (info.Logo is { } logo)
        {
            var picture = new Image { Name = "PanelLogo", Source = logo, Height = 190, MaxWidth = 620, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(picture, info.Game.Name); left.Children.Add(picture);
        }
        else
        {
            var name = Text(info.Game.Name, info.Game.Name.Length > 45 ? 44 : 64, FontWeight.Bold); name.Name = "PanelGameName"; name.TextWrapping = TextWrapping.Wrap; name.MaxLines = 3; name.MaxWidth = 760; name.HorizontalAlignment = HorizontalAlignment.Left;
            left.Children.Add(name);
        }
        var line = new WrapPanel { Margin = new Thickness(0, 64, 0, 0), ItemSpacing = 70, LineSpacing = 28 };
        foreach (var (name, value, label) in stats)
        {
            var big = Text(value, 42, FontWeight.Bold); big.Name = name;
            line.Children.Add(new StackPanel { Spacing = 6, Children = { big, Text(label, 23, brush: Muted) } });
        }
        if (stats.Count > 0) left.Children.Add(line);
        if (achievements is { } v) left.Children.Add(new Grid { ColumnDefinitions = { new(1, GridUnitType.Star) { MaxWidth = 700 } }, Children = { Bar(v.Unlocked, v.Defs.Count, "PanelProgress", new Thickness(0, 36, 0, 0)) } });
        if (lastName is null) return;
        var caption = Text(L.T("Última conquista"), 23, brush: Muted); caption.Margin = new Thickness(0, 56, 0, 8); left.Children.Add(caption);
        var text = Text(L.T($"{lastName}, {ago}"), 30, FontWeight.SemiBold); text.Name = "PanelLast"; text.TextWrapping = TextWrapping.Wrap; text.MaxLines = 2; text.MaxWidth = 700; text.HorizontalAlignment = HorizontalAlignment.Left; left.Children.Add(text);
    }

    private static Border Bar(int got, int total, string name, Thickness margin)
    {
        var fill = new Border { Background = Fg, CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
        var bar = new Border { Name = name, Height = 10, CornerRadius = new CornerRadius(5), Background = Track, Margin = margin, Child = fill, ClipToBounds = true };
        bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * got / Math.Max(1, total);
        AutomationProperties.SetName(bar, L.T($"{got} de {total} conquistas"));
        return bar;
    }

    private static TextBlock Text(string text, double size, FontWeight weight = FontWeight.Normal, IBrush? brush = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight, Foreground = brush ?? Fg, TextTrimming = TextTrimming.CharacterEllipsis };

    // ---- the menu and the questions ------------------------------------------------------------------------------------------------------------------

    private void ShowMenu()
    {
        back = null;
        string keep = rows.Count > 0 && selected < rows.Count ? rows[selected].Id : "";
        Clear();
        foreach (var item in GamePanel.Items(volume is not null, achievements is not null, pad is not null, goSofa is not null))
            switch (item)
            {
                case PanelItem.Continue: Add("Continue", Icons.Play, L.T("Continuar"), null, Close); break;
                case PanelItem.Volume: Add("Volume", Icons.Volume, L.T("Volume"), null, () => { }, bar: true); break;
                case PanelItem.Achievements:
                    var a = achievements!; string count = L.T($"{a.Unlocked} de {a.Defs.Count}");
                    Add("Achievements", Icons.Trophy, L.T("Conquistas"), AchievementsPage.LastUnlockText(a.Unlocks.Values.Select(u => u.At), DateTimeOffset.UtcNow) is { } last ? count + " · " + last : count, () => ShowList(!listHost.IsVisible)); break;
                case PanelItem.Controller: Add("Controller", Icons.Gamepad, L.T("Controle"), battery is { } p ? L.T($"{pad!.Name} · bateria {p}%") : pad!.Name, null); break;
                case PanelItem.Sofa: Add("Sofa", Icons.Tv, L.T("Ir para o modo sofá"), L.T("O jogo continua aberto"), () => { giveBack = false; goSofa!(); Close(); }); break;
                case PanelItem.CloseGame: Add("CloseGame", Icons.Close, L.T("Fechar jogo"), L.T("Pede confirmação"), AskClose, danger: true); break;
            }
        selected = Math.Max(0, rows.FindIndex(r => r.Id == keep)); Paint();
    }

    private void Clear() { menu.Children.Clear(); rows.Clear(); selected = 0; }

    private void Add(string id, string? icon, string title, string? sub, Action? act, bool danger = false, bool bar = false)
    {
        var glyph = icon is null ? null : UiKit.Icon(icon, icon == Icons.Close ? 20 : icon == Icons.Play ? 24 : 30, Fg); // these two fill their whole box
        if (glyph is not null) glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Text(title, 26, FontWeight.SemiBold); var small = bar || sub is not null ? Text(sub ?? "", bar ? 26 : 20, bar ? FontWeight.SemiBold : FontWeight.Normal) : null;
        Border? track = null, fill = null;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        if (bar)
        {
            Grid.SetColumn(small!, 1); small!.FontFeatures = FontFeatureCollection.Parse("tnum");
            fill = new Border { CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
            track = new Border { Height = 10, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = fill };
            var grab = new Border { Name = "PanelVolumeBar", Background = Brushes.Transparent, Padding = new Thickness(0, 7), Child = track, Cursor = new Cursor(StandardCursorType.Hand) }; // easier to hit than 10 px
            void To(PointerEventArgs e) { SetVolume((int)Math.Round(Math.Clamp(e.GetPosition(grab).X / grab.Bounds.Width, 0, 1) * 100 / GamePanel.VolumeStep) * GamePanel.VolumeStep); volume = ReadVolume(); PaintVolume(); e.Handled = true; }
            grab.PointerPressed += (_, e) => { e.Pointer.Capture(grab); To(e); };
            grab.PointerMoved += (_, e) => { if (ReferenceEquals(e.Pointer.Captured, grab)) To(e); };
            grab.PointerReleased += (_, e) => e.Handled = true;
            track.SizeChanged += (_, _) => PaintVolume();
            words.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), Children = { name, small } }); words.Children.Add(grab);
        }
        else { words.Children.Add(name); if (small is not null) words.Children.Add(small); }
        var content = new Grid { ColumnDefinitions = new(glyph is null ? "0,*" : "30,*"), ColumnSpacing = glyph is null ? 0 : 22, Children = { words } };
        Grid.SetColumn(words, 1); if (glyph is not null) content.Children.Add(glyph);
        var b = new Button
        {
            Name = "Panel_" + id, Content = content, MinHeight = 84, Padding = new Thickness(26, 14), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, FocusAdorner = null, Focusable = act is not null, IsHitTestVisible = act is not null,
        };
        AutomationProperties.SetName(b, sub is null ? title : title + ", " + sub);
        int index = rows.Count;
        if (act is not null) b.Click += (_, _) => { selected = index; Paint(); act(); };
        b.PointerMoved += (_, e) => // only a real movement chooses: the panel may open right under a resting pointer
        {
            var at = e.GetPosition(this); bool moved = pointer is { } p && p != at; pointer = at;
            if (moved && selected != index) { selected = index; Paint(); }
        };
        rows.Add(new(id, b, act is not null, danger, glyph, name, small, track, fill)); menu.Children.Add(b);
    }

    private void Paint()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; bool on = i == selected;
            IBrush text = r.Danger ? on ? RedOnFg : Red : on ? OnFg : Fg, back = on ? Fg : Brushes.Transparent;
            r.Button.Background = back; r.Title.Foreground = text; if (r.Icon is not null) r.Icon.Fill = text;
            foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) r.Button.Resources[key] = back;
            if (r.Sub is not null) r.Sub.Foreground = r.Track is not null ? text : on ? MutedOnFg : Muted;
            if (r.Track is not null) { r.Track.Background = on ? TrackOnFg : Track; r.Fill!.Background = text; }
        }
        if (rows.Count > 0) rows[selected].Button.Focus(); // for screen readers and the keyboard; the light row is the visible mark
        PaintVolume(); ShowHints();
    }

    private void PaintVolume()
    {
        if (volume is not { } v || rows.FirstOrDefault(r => r.Track is not null) is not { } r) return;
        r.Sub!.Text = v.Muted ? L.T("Mudo") : v.Percent + "%"; r.Fill!.Width = r.Track!.Bounds.Width * (v.Muted ? 0 : v.Percent) / 100;
        AutomationProperties.SetName(r.Button, L.T("Volume") + ", " + r.Sub.Text);
    }

    /// <summary>A question in the place of the menu; the first line is the safe answer and is the chosen one. <paramref name="cancel"/> is also what B and Esc do.</summary>
    private void Ask(string title, string message, string no, Action cancel, string? yes, Action? act)
    {
        ShowList(false); Clear(); back = cancel;
        var head = Text(title, 34, FontWeight.Bold); head.Name = "PanelQuestion"; head.TextWrapping = TextWrapping.Wrap; head.MaxLines = 3; head.Margin = new Thickness(26, 0, 26, 12); menu.Children.Add(head);
        var body = Text(message, 22, brush: Muted); body.Name = "PanelMessage"; body.TextWrapping = TextWrapping.Wrap; body.LineHeight = 32; body.Margin = new Thickness(26, 0, 26, 28); menu.Children.Add(body);
        Add("No", null, no, null, cancel);
        if (yes is not null) { Add("Yes", null, yes, null, act, danger: true); AutomationProperties.SetHelpText(rows[0].Button, title + " " + message); }
        Paint();
    }

    private void AskClose()
    {
        void Menu() { ShowMenu(); selected = rows.Count - 1; Paint(); }
        Ask(L.T($"Fechar {info.Game.Name}?"), L.T("O progresso que não foi salvo no jogo pode ser perdido."), L.T("Cancelar"), Menu, L.T("Fechar jogo"), async () =>
        {
            closingGame = true;
            Ask(L.T($"Fechando {info.Game.Name}…"), L.T("Se o jogo perguntar algo antes de fechar, volte a ele para responder."), L.T("Voltar ao jogo"), Close, null, null);
            await closeGame(AskForceAsync);
            closingGame = false;
            if (!leaving) Menu(); // still open: the user gave up, or Windows did not end it
        });
    }

    /// <summary>The second question of the normal closing path, here instead of in a dialog the panel would cover. Null when the panel is gone.</summary>
    private async Task<bool?> AskForceAsync(string title, string message, string yes)
    {
        if (leaving) return null;
        var answer = force = new();
        Ask(title, message, L.T("Cancelar"), () => answer.TrySetResult(false), yes, () => answer.TrySetResult(true));
        bool? result = await answer.Task; force = null;
        if (result == true && !leaving) Ask(L.T($"Fechando {info.Game.Name}…"), "", L.T("Voltar ao jogo"), Close, null, null);
        return result;
    }

    private void ShowHints()
    {
        bool list = listHost.IsVisible, question = back is not null;
        var (choose, leave) = family switch { null => ("Enter", "Esc"), GamepadFamily.PlayStation => ("✕", "○"), _ => ("A", "B") };
        hints.Children.Clear();
        if (!list) Hint(choose, L.T("Escolher"));
        Hint(leave, list ? L.T("Voltar") : question && rows.Count > 1 ? L.T("Cancelar") : L.T("Voltar ao jogo"));
        void Hint(string key, string text)
        {
            var letter = Text(key, 18, FontWeight.SemiBold); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center;
            hints.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = {
                new Border { MinWidth = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderBrush = Muted, BorderThickness = new Thickness(2), Padding = new Thickness(key.Length > 1 ? 14 : 0, 0), Child = letter },
                new TextBlock { Text = text, FontSize = 22, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center } } });
        }
    }

    // ---- achievements --------------------------------------------------------------------------------------------------------------------------------

    private void ShowList(bool show)
    {
        if (show && achievements is { } v)
        {
            listHost.Children.Clear();
            var title = Text(L.T("Conquistas"), 42, FontWeight.Bold);
            var count = Text(info.Game.Name + " · " + L.T($"{v.Unlocked} de {v.Defs.Count}"), 23, brush: Muted); count.Margin = new Thickness(0, 6, 0, 0); Grid.SetRow(count, 1);
            var bar = Bar(v.Unlocked, v.Defs.Count, "PanelListProgress", new Thickness(0, 24, 0, 24)); Grid.SetRow(bar, 2);
            listScroll.Content = new ItemsControl
            {
                Name = "PanelAchievementList", Margin = new Thickness(0, 0, 20, 0), ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()), // some games have hundreds
                ItemTemplate = new FuncDataTemplate<AchievementDef>((d, _) => d is null ? null : Achievement(v.Source.AppId, d, v.Unlocks.GetValueOrDefault(d.Id))),
                ItemsSource = v.Defs.OrderBy(d => v.Unlocks.ContainsKey(d.Id) ? 0 : 1).ThenByDescending(d => v.Unlocks.GetValueOrDefault(d.Id)?.At).ToList(),
            };
            listScroll.Offset = default; Grid.SetRow(listScroll, 3);
            listHost.Children.AddRange([title, count, bar, listScroll]);
        }
        listHost.IsVisible = show; left.IsVisible = !show; ShowHints();
    }

    private Control Achievement(string appId, AchievementDef d, AchievementUnlock? u)
    {
        bool got = u is not null, secret = d.Hidden && !got;
        var glyph = UiKit.Icon(got ? Icons.Trophy : Icons.Lock, 34, got ? Gold : Muted); glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var picture = new Image { Opacity = got ? 1 : 0.5 };
        var frame = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = Surface, Child = new Grid { Children = { glyph, picture } } };
        string name = secret ? L.T("Conquista secreta") : d.Name, file = secret ? "" : got || d.IconGray.Length == 0 ? d.Icon : d.IconGray;
        if (file.Length > 0) _ = LoadIcon();
        var title = Text(name, 24, FontWeight.SemiBold, got ? Fg : Muted); title.TextWrapping = TextWrapping.Wrap; title.MaxLines = 2;
        var words = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        string about = secret ? L.T("Continue jogando para descobrir.") : d.Description;
        if (about.Length > 0) { var t = Text(about, 19, brush: Muted); t.TextWrapping = TextWrapping.Wrap; t.MaxLines = 2; words.Children.Add(t); }
        if (got) words.Children.Add(Text(u!.At is { } at ? GamePanel.Ago(at, DateTimeOffset.UtcNow) : L.T("Obtida"), 18, brush: Gold));
        Grid.SetColumn(words, 1);
        var row = new Grid { Name = "PanelAch_" + d.Id, ColumnDefinitions = new("Auto,*"), ColumnSpacing = 22, MinHeight = 96, Margin = new Thickness(0, 0, 0, 14), Children = { frame, words } };
        AutomationProperties.SetName(row, name + " — " + (got ? L.T("desbloqueada") : L.T("bloqueada")));
        return row;

        async Task LoadIcon()
        {
            try { if (await LauncherPage.AchievementIconAsync(appId, file, life.Token) is { } path && GameArt.FromFile(path, false) is { } bmp) { picture.Source = bmp; glyph.IsVisible = false; } }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { } // no picture: the trophy or the lock stays
        }
    }

    // ---- input ---------------------------------------------------------------------------------------------------------------------------------------

    private void OnKey(object? sender, KeyEventArgs e)
    {
        PadNav? a = e.Key switch
        {
            Key.Up => PadNav.Up, Key.Down => PadNav.Down, Key.Left => PadNav.Left, Key.Right => PadNav.Right, Key.Enter or Key.Space => PadNav.Activate, Key.Escape => PadNav.Back,
            Key.Tab => e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? PadNav.Up : PadNav.Down, _ => null,
        };
        if (a is null) return;
        e.Handled = true; family = null; Apply(a.Value); ShowHints();
    }

    public void Apply(PadNav a)
    {
        if (leaving || rows.Count == 0) return;
        if (listHost.IsVisible)
        {
            if (a == PadNav.Back) ShowList(false);
            else if (a is PadNav.Up or PadNav.Down) listScroll.Offset = listScroll.Offset.WithY(Math.Clamp(listScroll.Offset.Y + (a == PadNav.Up ? -110 : 110), 0, Math.Max(0, listScroll.Extent.Height - listScroll.Viewport.Height)));
            return;
        }
        switch (a)
        {
            case PadNav.Up or PadNav.Down: selected = GamePanel.Move([.. rows.Select(r => r.Selectable)], selected, a == PadNav.Up ? -1 : 1); Paint(); break;
            case PadNav.Left or PadNav.Right when rows[selected].Track is not null && volume is { } v:
                SetVolume(GamePanel.StepVolume(v.Percent, a == PadNav.Left ? -1 : 1)); volume = ReadVolume(); PaintVolume(); break;
            case PadNav.Activate: rows[selected].Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
            case PadNav.Back: if (back is { } cancel) cancel(); else Close(); break;
        }
    }

    /// <summary>Every connected pad drives the panel, each from the moment its buttons were released; one that sleeps and comes back is read again.</summary>
    private async Task ReadPadsAsync(ControllersServices svc, CancellationToken ct)
    {
        var readers = new Dictionary<string, Task>();
        try
        {
            while (true)
            {
                try { foreach (var g in svc.Enumerate()) if (!readers.TryGetValue(g.Id, out var t) || t.IsCompleted) readers[g.Id] = Task.Run(() => ReadAsync(g), ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                await Task.Delay(3000, ct);
            }
        }
        catch (OperationCanceledException) { }

        async Task ReadAsync(GamepadInfo g)
        {
            var nav = new GamepadNavigator(); bool ready = false;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            void Do(IReadOnlyList<PadNav> actions) { foreach (var a in actions) Dispatcher.UIThread.Post(() => { if (family != g.Family) { family = g.Family; ShowHints(); } Apply(a); }); }
            _ = Task.Run(async () => { try { while (true) { await Task.Delay(60, stop.Token); lock (nav) Do(nav.Tick(Environment.TickCount64)); } } catch (OperationCanceledException) { } }); // a held direction repeats; a pad only reports changes
            try { await svc.Read(g, s => { lock (nav) if (ready |= GamePanel.Neutral(s)) Do(nav.Feed(s, Environment.TickCount64)); }, stop.Token); }
            catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
            finally { stop.Cancel(); }
        }
    }
}
