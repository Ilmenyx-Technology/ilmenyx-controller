// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>
/// Couch mode: "Início" (the chosen game takes the screen, rows of covers below) "Biblioteca" (a shelf of covers with filters and an on-screen keyboard)
/// and "Coleções" (a card per collection, which opens on the same shelf).
/// Drawn for a height of 1080 and scaled as a whole; the width is free, so any screen shape fills. It holds one focus of its own and moves its selection itself:
/// the pad (<see cref="Act"/>), the keyboard and the mouse end in the same few methods.
/// </summary>
internal sealed class SofaView : Border
{
    private enum Zone { Covers, Filters, Keys }
    private enum Tab { Home, Library, Collections }
    internal const double Side = 88;
    private const double MinWidth_ = 1400;

    private readonly LauncherPage page;
    private readonly ScaleTransform scale = new();
    private readonly Panel stage = new() { ClipToBounds = true }, home = new(), shelf = new();
    private readonly SofaCovers recent, all, grid;
    private readonly SofaCards cards;
    private readonly FadeArt hero = new(), light = new();
    private readonly TextBlock heroInitials = Initials();
    private readonly Panel titleBox = new() { Height = 200, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Side, 170, Side, 0), Transitions = [Fade()] };
    private readonly TextBlock rowOn = Text("SofaRow", 27, FontWeight.SemiBold, Palette.Fg), rowOff = Text("SofaOtherRow", 27, FontWeight.Normal, Palette.Muted), name = Text("SofaGameName", 33, FontWeight.Bold, Palette.Fg);
    private readonly TextBlock empty = Text("SofaEmpty", 30, FontWeight.Normal, Palette.Muted), notice = Text("SofaNotice", 22, FontWeight.Medium, Palette.Fg), query = Text("SofaQuery", 34, FontWeight.SemiBold, Palette.Fg), playText = Text("SofaPlayText", 27, FontWeight.SemiBold, Palette.OnFg);
    private readonly StackPanel homeMeta = Line("SofaMeta", 34), shelfMeta = Line("SofaShelfMeta", 34), homeHints = Line("SofaHints", 40), shelfHints = Line("SofaShelfHints", 40), chips = Line("SofaFilters", 14), tabs = Line("SofaTabs", 36), padBox = Line("SofaPad", 12);
    private readonly StackPanel actions = Line("SofaActions", 20);
    private readonly Button play, otherRow;
    private readonly Border noticeBox, keyPanel;
    private readonly List<Button> keys = [];

    private Tab tab; private string? opened; // the collection open on the shelf
    private bool OnShelf => tab == Tab.Library || opened is not null;
    private bool OnCards => tab == Tab.Collections && opened is null;
    private LibGame? carried; // the game chosen before the cards, which have none
    private bool secondRow, searching, typed;
    private Zone zone; private int key; private LibFilter filter = GameFilter.All; private string text = "";
    private IReadOnlyList<(LibFilter Filter, string Label)> filters = [];
    private GamepadFamily? pad; private GamepadBattery? battery;
    private int chosenGen, noticeGen;

    public event Action? Exit;
    public event Action<LibGame>? Details;
    /// <summary>The "O que jogar hoje?" card.</summary>
    public event Action? Pick;
    public TextBlock Clock { get; } = Text("SofaClock", 30, FontWeight.SemiBold, Palette.Fg);
    public LibGame? Chosen => OnCards ? null : (OnShelf ? grid : secondRow ? all : recent).Current;
    // What the fixtures read.
    public string Where => (OnCards ? "cards:" + (cards.Current?.Id ?? "pick") : opened is not null ? "collection:" + opened : OnShelf ? "shelf" : secondRow ? "all" : "recent") + (searching ? "+search" : "") + "/" + zone;
    public string Query => text;
    public LibFilter Filter => filter;
    public int RealizedCovers => grid.Realized + all.Realized + recent.Realized;

    public SofaView(LauncherPage page)
    {
        this.page = page;
        Name = "SofaView"; Focusable = true; FocusAdorner = null; Background = Palette.Bg; ClipToBounds = true;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite); // the chosen game is this control's name
        Child = new LayoutTransformControl { LayoutTransform = scale, Child = stage, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        SofaCovers Row(string n) => new(page, 210, 315, 26, false) { Name = n, Height = 351, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 642, 0, 0), Inner = new Thickness(Side, 18) };
        recent = Row("SofaRecent"); all = Row("SofaAll");
        grid = new(page, 222, 306, SofaLogic.ShelfGap, true) { Name = "SofaGrid", ClipToBounds = true, Margin = new Thickness(0, 206, 0, 150), Inner = new Thickness(Side, 26) };
        foreach (var c in new[] { recent, all, grid }) c.Picked += i => { if (i == c.Selected) { if (c == grid) SetZone(Zone.Covers); Act(PadNav.Activate); } else { c.Choose(i); if (c == grid) SetZone(Zone.Covers); Changed(); } };
        cards = new(page) { Name = "SofaCards", ClipToBounds = true, Margin = new Thickness(0, 122, 0, 150) };
        cards.Picked += i => { if (i == cards.Selected) Act(PadNav.Activate); else { cards.Choose(i); Changed(); } };

        // ---- Início ----
        var heroBox = new Panel { Height = 820, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Children = { hero, heroInitials }, OpacityMask = Ramp(false, (Colors.Black, 0.55), (Colors.Transparent, 1)) };
        play = Pill("SofaPlay", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { UiKit.Icon(Icons.Play, 26, Palette.OnFg), playText } }, Palette.Fg, () => Act(PadNav.Activate));
        var details = Pill("SofaDetails", Text("SofaDetailsText", 27, FontWeight.SemiBold, Palette.Fg, L.T("Detalhes")), Palette.Hover, () => Act(PadNav.Help));
        AutomationProperties.SetName(details, L.T("Detalhes"));
        actions.Children.Add(play); actions.Children.Add(details);
        otherRow = Bare("SofaSwitchRow", rowOff, () => { SwitchRow(!secondRow); });
        homeMeta.Margin = new Thickness(Side, 402, Side, 0); actions.Margin = new Thickness(Side, 462, Side, 0);
        homeMeta.VerticalAlignment = actions.VerticalAlignment = VerticalAlignment.Top;
        var rows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 36, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Side, 594, Side, 0), Children = { rowOn, otherRow } };
        homeHints.VerticalAlignment = VerticalAlignment.Bottom; homeHints.Margin = new Thickness(Side, 0, Side, 34);
        home.Children.AddRange([heroBox, Shade(Ramp(true, (Bg(0xF2), 0), (Bg(0xD0), 0.32), (Bg(0), 0.66))), Shade(Ramp(false, (Bg(0xC4), 0), (Bg(0), 0.18), (Bg(0), 0.42), (Bg(0xE6), 0.6), (Bg(0xFF), 0.76))), titleBox, homeMeta, actions, rows, recent, all, homeHints]);

        // ---- Biblioteca ----
        light.Opacity = Palette.IsLight ? 0.3 : 0.42;
        chips.Margin = new Thickness(Side, 134, Side, 0); chips.VerticalAlignment = VerticalAlignment.Top;
        shelfHints.HorizontalAlignment = HorizontalAlignment.Right; shelfHints.Margin = new Thickness(60, 0, 0, 0);
        var footer = new Border
        {
            Name = "SofaFooter", Height = 150, VerticalAlignment = VerticalAlignment.Bottom, Background = Solid(Bg(0xE6)), Padding = new Thickness(Side, 0),
            Child = new Grid { ColumnDefinitions = new("*,Auto"), Children = { new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true, Children = { name, shelfMeta } }, shelfHints } },
        };
        Grid.SetColumn(shelfHints, 1); name.TextTrimming = TextTrimming.CharacterEllipsis;
        keyPanel = BuildKeys();
        shelf.Children.AddRange([light, Shade(Ramp(false, (Bg(0x59), 0), (Bg(0xD1), 1))), chips, grid, cards, keyPanel, footer]);

        // ---- top bar, notice ----
        if (AppIcon.Symbol is { } symbol) tabs.Children.Add(new Image { Source = symbol, Width = 52, Height = 45, VerticalAlignment = VerticalAlignment.Center });
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 32, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { padBox, Clock } };
        AutomationProperties.SetName(Clock, L.T("Hora"));
        var top = new Panel { Name = "SofaTop", Height = 56, Margin = new Thickness(Side, 48, Side, 0), VerticalAlignment = VerticalAlignment.Top, Children = { tabs, status } };
        notice.TextWrapping = TextWrapping.Wrap; notice.MaxLines = 4; AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Assertive);
        noticeBox = new Border { Name = "SofaNoticeBox", MaxWidth = 760, Background = Palette.Panel, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(28, 18), Margin = new Thickness(Side, 122, Side, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Opacity = 0, Child = notice, Transitions = [Fade()] };
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center; empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center; empty.MaxWidth = 900;
        stage.Children.AddRange([home, shelf, empty, top, noticeBox]);

        SizeChanged += (_, e) => Fit(e.NewSize);
        AttachedToVisualTree += (_, _) => { page.SofaLibraryChanged += Reload; page.SofaStateChanged += ShowState; page.SofaStatus.PropertyChanged += OnStatus; Reload(); };
        DetachedFromVisualTree += (_, _) => { page.SofaLibraryChanged -= Reload; page.SofaStateChanged -= ShowState; page.SofaStatus.PropertyChanged -= OnStatus; chosenGen++; foreach (var c in new[] { recent, all, grid }) c.Show([], 0); cards.Clear(); hero.Clear(); FreeTitle(titleBox); light.Clear(); };
        PointerWheelChanged += (_, e) => { if (zone == Zone.Keys) SetZone(Zone.Covers); if (e.Delta.Y != 0) Act(tab != Tab.Home ? e.Delta.Y < 0 ? PadNav.Down : PadNav.Up : e.Delta.Y < 0 ? PadNav.Right : PadNav.Left); e.Handled = true; };
        secondRow = SofaLogic.Continue(page.SofaGames(), page.SofaLastPlayed).Count == 0;
    }

    private void Fit(Size s)
    {
        double px = ScaleTo(s, scale, stage) * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        foreach (var c in new[] { recent, all, grid }) c.PixelScale = px;
        cards.PixelScale = px;
    }

    /// <summary>Draws a stage made for a height of 1080 at any size; the width decides only on screens narrower than 4:3 (a TV on its side): everything still fits.</summary>
    internal static double ScaleTo(Size s, ScaleTransform scale, Panel stage)
    {
        if (s.Width <= 0 || s.Height <= 0) return 1;
        double k = Math.Min(s.Height / 1080, s.Width / MinWidth_);
        scale.ScaleX = scale.ScaleY = k; stage.Width = s.Width / k; stage.Height = s.Height / k;
        return k;
    }

    // ---------------------------------------------------------------- content

    /// <summary>Reads the library again (first show, scan finished, new cover, time recorded), keeping the chosen game.</summary>
    private void Reload()
    {
        bool none = Chosen is null && !OnCards; var was = Chosen ?? carried ?? page.SofaCurrent;
        var games = page.SofaGames(); var played = SofaLogic.Continue(games, page.SofaLastPlayed);
        filters = page.SofaFilters(); if (filters.All(f => f.Filter != filter)) filter = GameFilter.All;
        recent.Show(played, IndexOf(played, was), true); all.Show(games, IndexOf(games, was), true);
        if (played.Count == 0) secondRow = true; else if (none) secondRow = false; // opened while the library was still being read
        var collections = page.SofaCollections();
        if (collections.All(c => c.Id != opened)) opened = null; // deleted on the game's page
        var candidates = page.PickFactsNow().Where(f => !f.Finished && page.SofaCover(f.Game).Path is not null).Take(4).Select(f => f.Game).ToList();
        cards.Show([new(null, L.T("O que jogar hoje?"), L.T("Sorteia um jogo da sua biblioteca"), Icons.Dice, candidates), .. collections.Select(Card)]);
        FillShelf(was, true); ShowTab();
    }

    private SofaCard Card(GameCollection c)
    {
        var list = page.SofaCollection(c.Id);
        return new(c.Id, GameCollections.NameOf(c), GamesText(list.Count), c.Id switch { GameCollections.Favorites => Icons.Heart, GameCollections.Queue => Icons.Queue, GameCollections.Finished => Icons.Finished, _ => Icons.Games }, list);
    }
    private static string GamesText(int n) => n == 0 ? L.T("Nenhum jogo") : n == 1 ? L.T("1 jogo") : L.T($"{n} jogos");

    private static int IndexOf(IReadOnlyList<LibGame> list, LibGame? g) { for (int i = 0; i < list.Count; i++) if (list[i].Key == g?.Key) return i; return 0; }

    private void FillShelf(LibGame? keep, bool reload = false) { var list = opened is { } id ? page.SofaCollection(id) : page.SofaFiltered(filter, text); grid.Show(list, IndexOf(list, keep), reload); }

    private void ShowTab()
    {
        home.IsVisible = tab == Tab.Home; shelf.IsVisible = !home.IsVisible; grid.IsVisible = OnShelf; cards.IsVisible = OnCards;
        recent.IsVisible = !secondRow; all.IsVisible = secondRow;
        rowOn.Text = secondRow ? L.T("Todos os jogos") : L.T("Continuar jogando");
        rowOff.Text = secondRow ? "↑ " + L.T("Continuar jogando") : "↓ " + L.T("Todos os jogos");
        AutomationProperties.SetName(otherRow, secondRow ? L.T("Continuar jogando") : L.T("Todos os jogos"));
        otherRow.IsVisible = recent.Count > 0;
        keyPanel.IsVisible = searching; grid.Inner = new Thickness(searching ? 630 : Side, 26, Side, 26);
        ShowFilters(); Changed();
    }

    /// <summary>The selection moved: texts and buttons at once, pictures when the selection rests.</summary>
    private void Changed()
    {
        var g = Chosen; int gen = ++chosenGen;
        bool none = g is null && !OnCards; var card = OnCards ? cards.Current : null;
        empty.IsVisible = none; empty.Text = !none ? "" : page.SofaGames().Count == 0 ? page.SofaLibraryText : opened is not null ? L.T("Esta coleção está vazia. Para pôr um jogo aqui, abra os Detalhes dele e use Coleções, em Gerenciar.") : text.Trim().Length > 0 ? L.T("Nenhum jogo com esse nome.") : L.T("Nenhum jogo neste filtro.");
        empty.Margin = new Thickness(searching ? 540 : 0, 0, 0, 0);
        actions.IsVisible = rowOn.IsVisible = !none; name.Text = g?.Name ?? card?.Name ?? "";
        AutomationProperties.SetName(this, L.T("Modo sofá") + (g is not null ? ": " + g.Name : card is not null ? ": " + L.T("Coleções") + ", " + card.Name + ", " + card.Note : ""));
        ShowState();
        _ = AchievementsAsync(); _ = tab != Tab.Home ? LightAsync() : HeroAsync();

        async Task AchievementsAsync()
        {
            if (g is null) return;
            await Task.Delay(150); if (gen != chosenGen) return;
            if (await page.SofaAchievementsAsync(g) is { Total: > 0 } a && gen == chosenGen) { achieved = (g.Key, a.Got, a.Total); ShowState(); }
        }
        async Task LightAsync()
        {
            await Task.Delay(120); if (gen != chosenGen) return;
            string? path = (g ?? (card?.Id is null ? null : card.Games.FirstOrDefault())) is { } lit ? page.SofaCover(lit).Path : null;
            var b = await Task.Run(() => GameArt.Decode(path, 10)); // a handful of pixels stretched over the screen is already a soft light: no blur to compute
            if (gen == chosenGen) light.Show(b); else b?.Dispose();
        }
        async Task HeroAsync()
        {
            titleBox.Opacity = 0;
            await Task.Delay(120); if (gen != chosenGen) return;
            var (picture, logo) = await LoadArtAsync(page, g);
            if (gen != chosenGen) { picture?.Dispose(); logo?.Dispose(); return; }
            hero.Show(picture); ShowTitle(titleBox, heroInitials, g, picture is not null, logo);
        }
    }
    private (string Key, int Got, int Total)? achieved;

    /// <summary>The wide picture and the logo of a game, read off the UI thread; the caller owns both.</summary>
    internal static Task<(Bitmap? Picture, Bitmap? Logo)> LoadArtAsync(LauncherPage page, LibGame? g)
    {
        string? art = g is null ? null : page.SofaHero(g), logoFile = g is null ? null : page.SofaLogo(g); var bg = ((ISolidColorBrush)Palette.Bg).Color;
        return Task.Run(() =>
        {
            var l = GameArt.Decode(logoFile, 960);
            // A white logo on the light theme (or a black one on the dark) would vanish: the name in letters takes its place.
            if (l is not null && (GameArt.AverageColor(l) is not { } c || AmbientTint.Contrast(c, new(bg.R, bg.G, bg.B)) < 1.6)) { l.Dispose(); l = null; }
            return (GameArt.Decode(art, 1920), l);
        });
    }

    /// <summary>The logo, or the name in letters, and the faint initials behind a game with no picture.</summary>
    internal static void ShowTitle(Panel box, TextBlock initials, LibGame? g, bool picture, Bitmap? logo)
    {
        initials.Text = g is null ? "" : GameArt.Initials(g.Name); initials.Opacity = picture ? 0 : 0.1;
        FreeTitle(box);
        if (g is not null) box.Children.Add(logo is not null ? new Image { Name = "SofaLogo", Source = logo, MaxWidth = 520, MaxHeight = 200, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom } : BigName(g.Name));
        box.Opacity = 1;
    }
    internal static void FreeTitle(Panel box) { foreach (var old in box.Children.OfType<Image>()) (old.Source as Bitmap)?.Dispose(); box.Children.Clear(); }
    internal static TextBlock Initials() => new() { FontSize = 520, FontWeight = FontWeight.Bold, Foreground = Palette.Muted, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 90, 150, 0), IsHitTestVisible = false };

    private static TextBlock BigName(string n)
    {
        double size = n.Length <= 16 ? 84 : n.Length <= 34 ? 68 : 52;
        var t = Text("SofaTitle", size, FontWeight.Bold, Palette.Fg, n); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxLines = size > 52 ? 2 : 3; t.MaxWidth = 900; t.LineHeight = size * 1.12; t.VerticalAlignment = VerticalAlignment.Bottom;
        return t;
    }

    /// <summary>Everything that depends on the chosen game's state: known facts, the play button and the hints.</summary>
    private void ShowState()
    {
        var g = Chosen; var state = g is null ? SofaState.Idle : page.SofaStateOf(g);
        string?[] facts = g is null ? [OnCards && cards.Current is { } card ? card.Id is null || card.Games.Count == 0 ? card.Note : string.Join(" · ", card.Games.Take(3).Select(x => x.Name)) + (card.Games.Count > 3 ? " …" : "") : null] :
        [
            state == SofaState.Running ? L.T("Em execução") : null, SofaLogic.Played(page.SofaPlayedSeconds(g)), SofaLogic.PlayedAgo(page.SofaLastPlayed(g), DateTime.Now),
            achieved is { } a && a.Key == g.Key ? L.T($"{a.Got} de {a.Total} conquistas") : null,
        ];
        foreach (var line in new[] { homeMeta, shelfMeta })
        {
            line.Children.Clear();
            foreach (var f in facts.OfType<string>()) line.Children.Add(Text(null, 25, FontWeight.Normal, line == homeMeta ? Palette.Fg : Palette.Muted, f));
        }
        string act = PlayLabel(state);
        playText.Text = act; AutomationProperties.SetName(play, act); play.Opacity = state == SofaState.Opening ? 0.7 : 1;
        ShowHints(act);
    }

    private static string PlayLabel(SofaState s) => s switch { SofaState.Opening => L.T("Abrindo…"), SofaState.Running => OperatingSystem.IsWindows() ? L.T("Voltar ao jogo") : L.T("Em execução"), _ => L.T("Jogar") };

    private void OnStatus(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBlock.TextProperty) return;
        int gen = ++noticeGen;
        if (page.SofaStatus.Text is not { Length: > 0 } t) { noticeBox.Opacity = 0; return; }
        notice.Text = t; AutomationProperties.SetName(notice, t); noticeBox.Opacity = 1;
        DispatcherTimer.RunOnce(() => { if (gen == noticeGen) noticeBox.Opacity = 0; }, TimeSpan.FromSeconds(8));
    }

    // ---------------------------------------------------------------- pad, keyboard

    public void SetPad(GamepadFamily? family, GamepadBattery? level) { pad = family; battery = level; ShowTop(); ShowState(); }

    /// <summary>One action of the pad (or its key): what it does depends on the tab and on where the selection is.</summary>
    public void Act(PadNav a)
    {
        typed = false;
        switch (a)
        {
            case PadNav.SectionPrev or PadNav.SectionNext: SwitchTab((Tab)PadRouter.CycleTab((int)tab, 3, a == PadNav.SectionNext ? 1 : -1)); return;
            case PadNav.Back: Back(); return;
            case PadNav.Restore: if (zone == Zone.Keys) CloseSearch(keep: true); else OpenSearch(); return;
            case PadNav.Help: if (zone == Zone.Keys) Type(null); else if (Chosen is { } d) Details?.Invoke(d); return;
        }
        if (OnCards)
        {
            if (a != PadNav.Activate) { if (cards.Move(a)) Changed(); }
            else if (cards.Current is { Id: { } id }) { opened = id; FillShelf(null); ShowTab(); SetZone(Zone.Covers); }
            else Pick?.Invoke();
            return;
        }
        if (tab == Tab.Home)
        {
            if (a == PadNav.Activate) Play();
            else if (a is PadNav.Up or PadNav.Down) { if (recent.Count > 0 && secondRow == (a == PadNav.Up)) SwitchRow(!secondRow); }
            else { var row = secondRow ? all : recent; if (row.Move(a)) Changed(); }
            return;
        }
        switch (zone)
        {
            case Zone.Keys:
                if (a == PadNav.Activate) Press(key);
                else if (SofaLogic.MoveKey(a, key) is { } next) { key = next; ShowKeys(); }
                else if (grid.Count > 0) SetZone(Zone.Covers);
                break;
            case Zone.Filters:
                if (a is PadNav.Down or PadNav.Activate) { if (grid.Count > 0) SetZone(Zone.Covers); }
                else if (a is PadNav.Left or PadNav.Right) { int i = filters.ToList().FindIndex(f => f.Filter == filter) + (a == PadNav.Right ? 1 : -1); if (i >= 0 && i < filters.Count) SetFilter(filters[i].Filter); }
                break;
            default:
                if (a == PadNav.Activate) Play();
                else if (SofaLogic.Move(a, grid.Selected, grid.Count, grid.Columns) is null) { if (searching && a == PadNav.Left) SetZone(Zone.Keys); else if (!searching && opened is null && a == PadNav.Up) SetZone(Zone.Filters); }
                else if (grid.Move(a)) Changed();
                break;
        }
    }

    private void Play() { if (Chosen is { } g) _ = page.SofaPlayAsync(g); }

    private void Back()
    {
        if (searching || text.Length > 0) CloseSearch(keep: false);
        else if (zone == Zone.Filters && grid.Count > 0) SetZone(Zone.Covers);
        else if (opened is not null) { carried = Chosen ?? carried; opened = null; ShowTab(); ShowState(); }
        else Exit?.Invoke();
    }

    /// <summary>Goes to a game on Início (the one drawn, which is opening).</summary>
    public void Go(LibGame g) => SwitchTab(Tab.Home, g);

    private void SwitchRow(bool second) { var g = Chosen; secondRow = second; var row = second ? all : recent; if (g is not null && row.Find(g) is >= 0 and var i) row.Choose(i); ShowTab(); }

    private void SwitchTab(Tab to, LibGame? game = null)
    {
        if (to == tab && opened is null && game is null) return;
        var g = carried = game ?? Chosen ?? carried;
        searching = false; text = ""; zone = Zone.Covers; opened = null;
        if (to == Tab.Library) FillShelf(g);
        else if (to == Tab.Home && g is not null)
        {
            if (recent.Find(g) is >= 0 and var i) { recent.Choose(i); secondRow = false; } else if (all.Find(g) is >= 0 and var j) { all.Choose(j); secondRow = true; }
        }
        tab = to; ShowTab(); SetZone(Zone.Covers);
    }

    private void SetZone(Zone z) { zone = z; grid.Focused = z == Zone.Covers; ShowFilters(); ShowKeys(); ShowState(); }
    private void SetFilter(LibFilter f) { var g = Chosen; filter = f; FillShelf(g); ShowFilters(); Changed(); }

    private void OpenSearch()
    {
        var g = Chosen ?? carried; bool switching = tab != Tab.Library;
        tab = Tab.Library; opened = null; searching = true; key = 0; if (switching) FillShelf(g);
        ShowTab(); SetZone(Zone.Keys);
    }

    private void CloseSearch(bool keep)
    {
        var g = Chosen; searching = false; if (!keep) text = "";
        if (!keep) FillShelf(g);
        ShowTab(); SetZone(Zone.Covers);
    }

    private void Press(int k)
    {
        if (k == SofaLogic.KeyDone) CloseSearch(keep: true);
        else if (k == SofaLogic.KeyClear) { text = ""; Searched(); }
        else if (k == SofaLogic.KeyErase) Type(null);
        else Type(k == SofaLogic.KeySpace ? " " : SofaLogic.Keys[k].ToString());
    }

    /// <summary>Adds what was typed; null erases the last character.</summary>
    private void Type(string? t)
    {
        text = t is null ? text.Length > 0 ? text[..^1] : "" : (text + t).TrimStart(); if (text.Length > 40) text = text[..40];
        Searched();
    }
    private void Searched() { var g = Chosen; FillShelf(g); ShowKeys(); ShowFilters(); Changed(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        if (zone == Zone.Keys && e.Key == Key.Back) { Type(null); e.Handled = true; return; }
        if (zone == Zone.Keys && e.Key == Key.Enter && typed) { CloseSearch(keep: true); e.Handled = true; return; } // Enter after typing means "done", not the highlighted key
        if (KeyAction(e.Key) is not { } action || zone == Zone.Keys && e.Key == Key.Space) return;
        Act(action); e.Handled = true;
    }

    /// <summary>The keys that stand for the pad's buttons.</summary>
    internal static PadNav? KeyAction(Key k) => k switch
    {
        Key.Up => PadNav.Up, Key.Down => PadNav.Down, Key.Left => PadNav.Left, Key.Right => PadNav.Right, Key.Enter => PadNav.Activate, Key.Escape => PadNav.Back,
        Key.PageUp => PadNav.SectionPrev, Key.PageDown => PadNav.SectionNext, Key.F3 => PadNav.Restore, Key.Space => PadNav.Help, _ => null,
    };

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (zone != Zone.Keys || e.Text is not { Length: > 0 } t || t.Any(char.IsControl)) return;
        Type(t); typed = true; e.Handled = true;
    }

    // ---------------------------------------------------------------- drawing

    private void ShowTop()
    {
        var symbol = tabs.Children.OfType<Image>().FirstOrDefault(); tabs.Children.Clear(); if (symbol is not null) tabs.Children.Add(symbol);
        string[] sides = pad is { } f ? PadRouter.Glyphs(f).Shoulders.Split('/') : ["PgUp", "PgDn"];
        tabs.Children.Add(KeyCap(sides[0], true));
        foreach (var (label, to) in new[] { (L.T("Início"), Tab.Home), (L.T("Biblioteca"), Tab.Library), (L.T("Coleções"), Tab.Collections) })
        {
            var t = Bare("SofaTab" + to, Text(null, 24, FontWeight.SemiBold, to == tab ? Palette.Fg : Palette.Muted, label), () => SwitchTab(to));
            AutomationProperties.SetName(t, label); tabs.Children.Add(t);
        }
        tabs.Children.Add(KeyCap(sides[1], true));
        padBox.Children.Clear();
        if (pad is not null && battery?.PercentText is { } percent)
        {
            var icon = UiKit.Icon(Icons.Gamepad, 32, Palette.Muted); icon.Height = 22; padBox.Children.Add(icon); padBox.Children.Add(Text(null, 24, FontWeight.SemiBold, Palette.Muted, percent + "%"));
            AutomationProperties.SetName(padBox, L.T($"Bateria do controle: {percent}%"));
        }
    }

    private void ShowFilters()
    {
        ShowTop();
        chips.Children.Clear(); chips.IsVisible = !searching && OnShelf;
        if (opened is { } id && page.SofaCollections().FirstOrDefault(c => c.Id == id) is { } open)
        {
            chips.Spacing = 24; chips.RenderTransform = null;
            chips.Children.Add(Text("SofaCollectionName", 36, FontWeight.Bold, Palette.Fg, GameCollections.NameOf(open))); chips.Children.Add(Text("SofaCollectionCount", 25, FontWeight.Normal, Palette.Muted, GamesText(grid.Count)));
            return;
        }
        chips.Spacing = 14;
        if (text.Trim().Length > 0) chips.Children.Add(Chip("SofaSearchChip", "“" + text.Trim() + "”", true, false, OpenSearch));
        foreach (var (f, label) in filters) chips.Children.Add(Chip("SofaFilter_" + f, label, f == filter, f == filter && zone == Zone.Filters, () => SetFilter(f)));
        Dispatcher.UIThread.Post(ScrollFilters, DispatcherPriority.Loaded);
    }

    /// <summary>With many collections the line of filters is longer than the screen: it slides, as the covers of a row do, to keep the chosen one in sight.</summary>
    private void ScrollFilters()
    {
        if (opened is not null || filters.ToList().FindIndex(f => f.Filter == filter) is not (>= 0 and var i) || chips.Children.ElementAtOrDefault(chips.Children.Count - filters.Count + i) is not { } chip) return;
        double room = stage.Bounds.Width - 2 * Side, end = chips.Children[^1].Bounds.Right, x = Math.Clamp(room / 2 - chip.Bounds.Center.X, Math.Min(0, room - end), 0);
        chips.RenderTransform = x < 0 ? new TranslateTransform(x, 0) : null;
    }

    internal static Control Chip(string n, string label, bool on, bool focused, Action click)
    {
        var b = Bare(n, Text(null, 23, FontWeight.SemiBold, on ? Palette.OnFg : Palette.Muted, label), click);
        b.Padding = new Thickness(26, 11); b.CornerRadius = new CornerRadius(IlmenyxTheme.Pill); Paint(b, on ? Palette.Fg : Palette.Hover); AutomationProperties.SetName(b, label);
        return Ringed(b, focused);
    }

    /// <summary>A pill with the ring of the focus around it.</summary>
    internal static Panel Ringed(Button b, bool focused) => new() { Children = { b, new Border { BorderBrush = Palette.Fg, BorderThickness = new Thickness(4), Margin = new Thickness(-8), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), IsHitTestVisible = false, IsVisible = focused } } };

    private Border BuildKeys()
    {
        var pad = new Grid { ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("*", 12))), RowDefinitions = new("76,76,76,76,76,76,76"), Margin = new Thickness(-5, 0) };
        string[] words = [L.T("Espaço"), "⌫", L.T("Limpar"), L.T("Concluir")];
        for (int i = 0; i <= SofaLogic.KeyDone; i++)
        {
            int k = i; bool letter = i < SofaLogic.KeySpace; string label = letter ? SofaLogic.Keys[i].ToString() : words[i - SofaLogic.KeySpace];
            var b = Bare("SofaKey_" + i, Text(null, letter || i == SofaLogic.KeyErase ? 28 : 20, FontWeight.SemiBold, Palette.Fg, label), () => { key = k; if (zone != Zone.Keys) SetZone(Zone.Keys); ShowKeys(); Press(k); });
            b.Margin = new Thickness(5); b.CornerRadius = new CornerRadius(16); b.HorizontalAlignment = HorizontalAlignment.Stretch; b.VerticalAlignment = VerticalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; b.VerticalContentAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(b, i == SofaLogic.KeyErase ? L.T("Apagar letra") : label);
            Grid.SetRow(b, letter ? i / SofaLogic.KeyColumns : 6); Grid.SetColumn(b, letter ? i % SofaLogic.KeyColumns * 2 : (i - SofaLogic.KeySpace) * 3); Grid.SetColumnSpan(b, letter ? 2 : 3);
            keys.Add(b); pad.Children.Add(b);
        }
        query.TextTrimming = TextTrimming.PrefixCharacterEllipsis; AutomationProperties.SetLiveSetting(query, AutomationLiveSetting.Polite);
        var field = new Border { Name = "SofaSearchField", Height = 76, CornerRadius = new CornerRadius(20), Background = Palette.Hover, Padding = new Thickness(24, 0), Margin = new Thickness(0, 0, 0, 22), Child = new DockPanel { Children = { Docked(UiKit.Icon(Icons.Search, 30, Palette.Muted)), query } } };
        return new Border { Name = "SofaKeyboard", Width = 482, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Side, 134, 0, 0), IsVisible = false, Child = new StackPanel { Children = { field, pad } } };

        static Control Docked(Control c) { DockPanel.SetDock(c, Dock.Left); c.Margin = new Thickness(0, 0, 16, 0); return c; }
    }

    private void ShowKeys()
    {
        query.Text = text.Length > 0 ? text : L.T("Buscar jogo…"); query.Foreground = text.Length > 0 ? Palette.Fg : Palette.Muted; AutomationProperties.SetName(query, query.Text);
        for (int i = 0; i < keys.Count; i++) { bool on = zone == Zone.Keys && i == key; Paint(keys[i], on ? Palette.Fg : Palette.Hover); ((TextBlock)keys[i].Content!).Foreground = on ? Palette.OnFg : Palette.Fg; }
    }

    private void ShowHints(string play)
    {
        var g = pad is { } f ? PadRouter.Glyphs(f) : ("", "Enter", "Esc", L.T("Espaço")); string top = pad is { } f2 ? PadRouter.TopGlyph(f2) : "F3";
        var list = new List<(string Key, string Text, PadNav Action)>();
        if (zone == Zone.Keys) list.AddRange([(g.Item2, L.T("Digitar"), PadNav.Activate), (pad is null ? "Backspace" : g.Item4, L.T("Apagar letra"), PadNav.Help), (top, L.T("Concluir"), PadNav.Restore)]);
        else if (Chosen is not null) list.AddRange([(g.Item2, zone == Zone.Filters ? L.T("Selecionar") : play, PadNav.Activate), (g.Item4, L.T("Detalhes"), PadNav.Help), (top, L.T("Buscar"), PadNav.Restore)]);
        else if (OnCards) list.AddRange([(g.Item2, cards.Current?.Id is null ? L.T("Sortear") : L.T("Abrir"), PadNav.Activate), (top, L.T("Buscar"), PadNav.Restore)]);
        list.Add((g.Item3, searching ? L.T("Cancelar") : text.Length > 0 ? L.T("Limpar busca") : zone == Zone.Filters || opened is not null ? L.T("Voltar") : tab != Tab.Home ? L.T("Sair") : L.T("Sair do modo sofá"), PadNav.Back));
        foreach (var line in new[] { homeHints, shelfHints }) FillHints(line, list, pad is null, Act);
    }

    internal static void FillHints(StackPanel line, List<(string Key, string Text, PadNav Action)> list, bool keyboard, Action<PadNav> act)
    {
        line.Children.Clear();
        foreach (var (k, t, action) in list)
        {
            var b = Bare("SofaHint_" + action, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { KeyCap(k, keyboard), Text(null, 22, FontWeight.Normal, Palette.Muted, t) } }, () => act(action));
            AutomationProperties.SetName(b, k + " " + t); line.Children.Add(b);
        }
    }

    /// <summary>A button of the pad as drawn in the hints: the circled letters of <see cref="PadRouter.Glyphs"/> become a letter in the circle drawn here.</summary>
    private static Border KeyCap(string label, bool square) => new()
    {
        MinWidth = 38, Height = 38, BorderThickness = new Thickness(2), BorderBrush = Palette.Muted, CornerRadius = new CornerRadius(square ? 10 : 19), Padding = new Thickness(square ? 9 : 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = Text(null, 18, FontWeight.SemiBold, Palette.Fg, label is [>= 'Ⓐ' and <= 'Ⓩ'] ? ((char)(label[0] - 'Ⓐ' + 'A')).ToString() : label, HorizontalAlignment.Center),
    };

    internal static TextBlock Text(string? name, double size, FontWeight weight, IBrush brush, string text = "", HorizontalAlignment align = HorizontalAlignment.Left) =>
        new() { Name = name, Text = text, FontSize = size, FontWeight = weight, Foreground = brush, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center };

    internal static StackPanel Line(string name, double spacing) => new() { Name = name, Orientation = Orientation.Horizontal, Spacing = spacing, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A mouse and screen-reader target. It never takes the focus: this view keeps it and moves its own selection.</summary>
    internal static Button Bare(string name, Control content, Action click)
    {
        var b = new Button { Name = name, Content = content, Focusable = false, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), ClipToBounds = false, VerticalAlignment = VerticalAlignment.Center };
        Paint(b, Brushes.Transparent); b.Click += (_, _) => click();
        return b;
    }

    private static void Paint(Button b, IBrush background)
    {
        b.Background = background;
        foreach (var k in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[k] = background;
        foreach (var k in new[] { "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" }) b.Resources[k] = Brushes.Transparent;
    }

    internal static Button Pill(string name, Control content, IBrush background, Action click)
    {
        var b = Bare(name, content, click); b.Height = 72; b.Padding = new Thickness(44, 0); b.CornerRadius = new CornerRadius(IlmenyxTheme.Pill); b.VerticalContentAlignment = VerticalAlignment.Center; Paint(b, background);
        return b;
    }

    internal static DoubleTransition Fade() => new() { Property = OpacityProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium };
    internal static Color Bg(byte alpha) { var c = ((ISolidColorBrush)Palette.Bg).Color; return Color.FromArgb(alpha, c.R, c.G, c.B); }
    private static SolidColorBrush Solid(Color c) => new(c);
    internal static Border Shade(IBrush b) => new() { Background = b, IsHitTestVisible = false };
    internal static LinearGradientBrush Ramp(bool across, params (Color Color, double At)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = across ? new RelativePoint(1, 0, RelativeUnit.Relative) : new RelativePoint(0, 1, RelativeUnit.Relative) };
        foreach (var (c, at) in stops) b.GradientStops.Add(new GradientStop(c, at));
        return b;
    }
}

/// <summary>A picture that fades in over the previous one and frees the one before it.</summary>
internal sealed class FadeArt : Panel
{
    private readonly Border back = new(), front = new();
    private Bitmap? shown, under;
    public FadeArt() { IsHitTestVisible = false; Children.Add(back); Children.Add(front); }

    /// <summary>Takes ownership of <paramref name="art"/>; null fades to the plain background.</summary>
    public void Show(Bitmap? art)
    {
        under?.Dispose(); under = shown; shown = art;
        back.Background = front.Background;
        front.Transitions = null; front.Opacity = 0;
        front.Background = art is null ? Palette.Bg : new ImageBrush { Source = art, Stretch = Stretch.UniformToFill };
        front.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = IlmenyxTheme.Premium }];
        Dispatcher.UIThread.Post(() => front.Opacity = 1, DispatcherPriority.Render);
    }

    public void Clear() { back.Background = front.Background = null; under?.Dispose(); shown?.Dispose(); under = shown = null; }
}

/// <summary>Covers in one row or in a grid. Only the covers on screen and one line around them exist, each with its own decoded picture, so the size of the library does not matter.</summary>
internal sealed class SofaCovers : Panel
{
    private sealed record Cell(Button Button, Border Ring, Border Face, Grid Body) { public Bitmap? Art; public bool Gone; }

    private readonly LauncherPage page; private readonly bool isGrid;
    private readonly double wantW, ratio, gap;
    private readonly Canvas track = new();
    private readonly Dictionary<int, Cell> cells = [];
    private IReadOnlyList<LibGame> items = [];
    private int first; private bool focused = true; private Thickness inner;
    private double cellW, cellH;

    public event Action<int>? Picked;
    public int Selected { get; private set; }
    public int Count => items.Count;
    public int Columns { get; private set; } = 1;
    public int Realized => cells.Count;
    public LibGame? Current => Selected < items.Count ? items[Selected] : null;
    /// <summary>Screen pixels per design pixel: how large the pictures are decoded.</summary>
    public double PixelScale { get; set; } = 1;
    /// <summary>Space between the control and the covers; it also holds the ring of the ones at the edge.</summary>
    public Thickness Inner { get => inner; set { if (inner == value) return; inner = value; Arrange_(true); } }
    public bool Focused { get => focused; set { focused = value; Paint(); } }

    public SofaCovers(LauncherPage page, double width, double height, double gap, bool grid)
    {
        this.page = page; isGrid = grid; wantW = cellW = width; cellH = height; ratio = height / width; this.gap = gap;
        Children.Add(track); SizeChanged += (_, _) => Arrange_(true);
    }

    public int Find(LibGame g) { for (int i = 0; i < items.Count; i++) if (items[i].Key == g.Key) return i; return -1; }

    /// <param name="reload">The covers may have changed: every picture is read again. Otherwise (typing filters on each letter) the covers that stay keep theirs.</param>
    public void Show(IReadOnlyList<LibGame> list, int selected, bool reload = false)
    {
        var keep = reload ? [] : cells.ToDictionary(c => items[c.Key].Key, c => c.Key);
        var moved = list.Select((g, i) => (i, was: keep.GetValueOrDefault(g.Key, -1))).Where(x => x.was >= 0).ToDictionary(x => x.i, x => cells[x.was]);
        Drop(i => !moved.ContainsValue(cells[i]));
        cells.Clear(); foreach (var (i, c) in moved) cells[i] = c;
        items = list; Selected = Math.Clamp(selected, 0, Math.Max(0, list.Count - 1)); Arrange_(true);
    }

    public void Choose(int i) { Selected = Math.Clamp(i, 0, Math.Max(0, items.Count - 1)); Arrange_(false); }

    /// <summary>False when the selection did not move.</summary>
    public bool Move(PadNav a) { if (SofaLogic.Move(a, Selected, Count, isGrid ? Columns : Count) is not { } n || n == Selected) return false; Choose(n); return true; }

    private void Arrange_(bool jump)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double w = Bounds.Width - inner.Left - inner.Right, h = Bounds.Height - inner.Top;
        if (isGrid)
        {
            var (n, cover) = SofaLogic.Shelf(w);
            if (n != Columns || cover != cellW) { Columns = n; cellW = cover; cellH = Math.Round(cover * ratio); Drop(_ => true); }
        }
        else Columns = 1;
        double pitchX = cellW + gap, pitchY = cellH + gap;
        int line = isGrid ? Selected / Columns : Selected, lines = isGrid ? (items.Count + Columns - 1) / Columns : items.Count, fit = Math.Max(1, (int)((isGrid ? h + gap : w + gap) / (isGrid ? pitchY : pitchX)));
        first = SofaLogic.Scroll(line, first, fit, lines);
        int from = Math.Max(0, first - 2) * Columns, to = Math.Min(items.Count, (first + fit + 2) * Columns);
        Drop(i => i < from || i >= to);
        for (int i = from; i < to; i++)
        {
            if (!cells.TryGetValue(i, out var c)) { c = Make(i); cells[i] = c; track.Children.Add(c.Button); }
            Canvas.SetLeft(c.Button, isGrid ? i % Columns * pitchX : i * pitchX); Canvas.SetTop(c.Button, isGrid ? i / Columns * pitchY : 0);
        }
        track.Transitions = jump ? null : [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }];
        track.RenderTransform = TransformOperations.Parse(string.Create(CultureInfo.InvariantCulture, $"translate({inner.Left - (isGrid ? 0 : first * pitchX)}px,{inner.Top - (isGrid ? first * pitchY : 0)}px)"));
        Paint();
    }

    private void Paint()
    {
        foreach (var (i, c) in cells)
        {
            bool on = i == Selected && focused;
            c.Ring.Opacity = on ? 1 : 0; c.Face.Opacity = isGrid || on ? 1 : 0.72; c.Button.ZIndex = on ? 1 : 0;
            c.Body.RenderTransform = TransformOperations.Parse(on && isGrid ? "scale(1.04)" : "scale(1)");
        }
    }

    private void Drop(Func<int, bool> which)
    {
        foreach (int i in cells.Keys.Where(which).ToList()) { var c = cells[i]; cells.Remove(i); c.Gone = true; track.Children.Remove(c.Button); c.Face.Background = null; c.Art?.Dispose(); }
    }

    private Cell Make(int i)
    {
        var g = items[i];
        var face = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = Palette.Card, Transitions = [SofaView.Fade()] };
        var ring = new Border { BorderBrush = Palette.Fg, BorderThickness = new Thickness(5), Margin = new Thickness(-10), CornerRadius = new CornerRadius(24), IsHitTestVisible = false, Opacity = 0, Transitions = [SofaView.Fade()] };
        var body = new Grid { Width = cellW, Height = cellH, Children = { ring, face }, RenderTransformOrigin = RelativePoint.Center, RenderTransform = TransformOperations.Parse("scale(1)"), Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }] };
        var button = SofaView.Bare("SofaGame_" + LauncherPage.SafeName(g.Key), body, () => { if (Find(g) is >= 0 and var at) Picked?.Invoke(at); });
        AutomationProperties.SetName(button, g.Name);
        var cell = new Cell(button, ring, face, body);
        _ = LoadAsync();
        return cell;

        async Task LoadAsync()
        {
            var (path, portrait) = page.SofaCover(g);
            // A wide image is cropped to a vertical cover, so it needs about three times the width to stay sharp.
            int width = (int)Math.Clamp(cellW * PixelScale * 1.1 * (portrait ? 1 : 3.2), 200, portrait ? 600 : 1280);
            var art = path is null ? null : await Task.Run(() => cell.Gone ? null : GameArt.Decode(path, width));
            if (cell.Gone) { art?.Dispose(); return; }
            if (art is not null) { cell.Art = art; face.Background = new ImageBrush { Source = art, Stretch = Stretch.UniformToFill }; return; }
            face.Child = new Panel
            {
                Children =
                {
                    new TextBlock { Text = GameArt.Initials(g.Name), FontSize = cellW * 0.4, FontWeight = FontWeight.Bold, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 40) },
                    new TextBlock { Text = g.Name, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Palette.Fg, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 0, 16, 18) },
                },
            };
        }
    }
}
