// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>
/// Diário: the time played by week, the last sessions, the games left aside and the year, from the sessions Ilmenyx recorded (<see cref="PlayDiary"/>). Local data only.
/// The old totals of the profiles have no date, so they never enter a week or a year. Everything is a focusable row, so the pad and the keyboard also scroll the page.
/// </summary>
public sealed class DiaryPage : StackPanel
{
    private const int Step = 10, IdleStep = 5;
    private readonly LauncherPage page; private readonly Func<Window?> owner;
    private int sessionsShown = Step, idleShown = IdleStep, generation; private int? year;

    /// <summary>A game was chosen: the window opens its page.</summary>
    internal event Action<LibGame>? GameAsked;
    /// <summary>"Sortear um deles": the window opens the draw among the games left aside.</summary>
    internal event Action? PickAsked;

    public DiaryPage(LauncherPage page, Func<Window?> owner)
    {
        this.page = page; this.owner = owner; Name = "DiaryPage";
        AttachedToVisualTree += (_, _) => page.SofaLibraryChanged += Changed; // raised when a session ends, when the library is read and when a cover arrives
        DetachedFromVisualTree += (_, _) => page.SofaLibraryChanged -= Changed;
    }

    private void Changed() { if (IsEffectivelyVisible) Refresh(); }
    internal void FocusPick() => Focus("BtnDiaryPick");
    private void Focus(string name) => Dispatcher.UIThread.Post(() => this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);

    /// <summary>The line that says the focused week sits above the bars: the whole card must be on screen.</summary>
    private void BringIntoViewTop() => this.BringIntoView(new Rect(0, 0, 1, Math.Min(Bounds.Height, 280)));

    public void Refresh() => _ = RefreshAsync();

    /// <param name="focus">Control to focus afterwards; by default the one that has the focus now, rebuilt.</param>
    private async Task RefreshAsync(string? focus = null)
    {
        int gen = ++generation; IReadOnlyList<PlaySession> sessions = []; string? problem = null; string path = page.DiaryPath;
        try { sessions = await Task.Run(() => PlayDiary.Read(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = L.T("Não consegui ler o diário: ") + e.Message; }
        if (gen != generation) return;
        focus ??= TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { Name: { } name } f && this.IsVisualAncestorOf(f) ? name : null;
        Build(sessions, problem); Chain();
        if (focus is not null) Focus(focus);
    }

    /// <summary>Up and Down go through the page in order: by distance alone they would skip the small buttons and leave the page at the year's tiles.</summary>
    private void Chain()
    {
        var bars = this.GetLogicalDescendants().OfType<UniformGrid>().FirstOrDefault(u => u.Name == "DiaryBars")?.Children.ToList() ?? [];
        var stops = this.GetLogicalDescendants().OfType<Control>().Where(c => c is Button or ComboBox && !bars.Contains(c)).ToList();
        for (int i = 1; i < stops.Count; i++) { XYFocus.SetDown(stops[i - 1], stops[i]); XYFocus.SetUp(stops[i], stops[i - 1]); }
        if (bars.Count == 0 || stops.Count == 0) return;
        foreach (var b in bars) XYFocus.SetDown(b, stops[0]);
        XYFocus.SetUp(stops[0], bars[^1]);
    }

    private void Build(IReadOnlyList<PlaySession> sessions, string? problem)
    {
        var now = DateTimeOffset.Now; var zone = TimeZoneInfo.Local; var games = page.DiaryGames();
        Children.Clear();
        Children.Add(UiKit.PageHeader(L.T("Diário"), L.T("Só entram os jogos abertos pelo Ilmenyx, a partir de 1 minuto. Tudo fica neste PC.")));
        if (sessions.Count == 0)
            Children.Add(UiKit.Card(new TextBlock { Name = "DiaryEmpty", TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted, FontSize = 13, Text = problem ?? L.T("O diário começa na próxima vez que você abrir um jogo pelo Ilmenyx.") }));
        else { AddWeeks(sessions, now, zone); AddSessions(sessions, now, zone, games); }
        AddIdle(now);
        if (sessions.Count == 0) return;
        AddYear(sessions, zone, games);
        var clear = new Button { Name = "BtnDiaryClear", Content = L.T("Apagar diário"), FontSize = 12, Foreground = Palette.Muted, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(12, 7), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(clear, L.T("Apagar diário")); clear.Click += async (_, _) => await ClearAsync();
        Children.Add(clear);
    }

    private async Task ClearAsync()
    {
        if (owner() is not { } window || !await ConfirmDialog.AskAsync(window, L.T("Apagar o diário?"), L.T("As sessões registradas serão apagadas e não há como recuperá-las. O tempo total de cada jogo continua."), L.T("Apagar"), L.T("Cancelar"))) return;
        string path = page.DiaryPath;
        try { await Task.Run(() => PlayDiary.Delete(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await new ConfirmDialog(L.T("Não consegui apagar o diário"), e.Message, L.T("Entendi"), L.T("Fechar")).ShowDialog<bool?>(window); }
        sessionsShown = Step; year = null;
        await RefreshAsync();
    }

    // ---------------------------------------------------------------- weeks

    private static string DayText(DateOnly d) => d.ToString(L.Current == "en" ? "MMM d" : "d MMM", CultureInfo.CurrentCulture);
    private static string RangeText(DateOnly start) => L.T($"{DayText(start)} a {DayText(start.AddDays(6))}");

    private void AddWeeks(IReadOnlyList<PlaySession> sessions, DateTimeOffset now, TimeZoneInfo zone)
    {
        var weeks = PlayDiary.Weeks(sessions, now, L.FirstDayOfWeek, zone); var current = weeks[^1];
        var left = new StackPanel { Name = "DiaryWeek", VerticalAlignment = VerticalAlignment.Center, Children = {
            UiKit.Label(L.T("ESTA SEMANA")),
            new TextBlock { Name = "DiaryWeekTime", Text = LauncherPage.PlayTimeText(current.Seconds), FontSize = 32, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 4, 0, 0) },
            new TextBlock { Text = RangeText(current.Start), FontSize = 12.5, Foreground = Palette.Muted } } };
        if (PlayDiary.Comparison(current.Seconds, weeks[^2].Seconds, LauncherPage.PlayTimeText) is { } comparison)
            left.Children.Add(new TextBlock { Name = "DiaryComparison", Text = comparison, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });

        // One bar per week. The line above them says the week under the mouse or the focus, else the current one.
        string Say(DiaryWeek w) => RangeText(w.Start) + ": " + (w.Before ? L.T("antes do diário") : LauncherPage.PlayTimeText(w.Seconds));
        var readout = new TextBlock { Name = "DiaryReadout", Text = Say(current), FontSize = 12.5, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Right };
        var bars = new UniformGrid { Name = "DiaryBars", Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(bars, L.T("Tempo jogado nas últimas 12 semanas"));
        KeyboardNavigation.SetTabNavigation(bars, KeyboardNavigationMode.Once);
        double max = weeks.Max(w => w.Seconds); var top = weeks.MaxBy(w => w.Seconds);
        for (int i = 0; i < weeks.Count; i++)
        {
            var w = weeks[i]; bool now_ = w == current;
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = {
                new TextBlock { Text = w.Seconds > 0 && (now_ || w == top) ? LauncherPage.PlayTimeText(w.Seconds) : "", FontSize = 10.5, Foreground = now_ ? Palette.Fg : Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(-20, 0, -20, 3) },
                new Border { Height = w.Seconds > 0 ? Math.Max(3, 96 * w.Seconds / max) : 0, MaxWidth = 30, Margin = new Thickness(5, 0), HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(4, 4, 0, 0), Background = Palette.Accent, Opacity = now_ ? 1 : 0.55 } } };
            var date = new TextBlock { Text = (weeks.Count - 1 - i) % 2 == 0 ? DayText(w.Start) : "", FontSize = 10.5, Foreground = now_ ? Palette.Fg : Palette.Faint, FontWeight = now_ ? FontWeight.SemiBold : FontWeight.Normal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(-20, 5, -20, 2) };
            var line = new Border { Height = 1, Background = Palette.Line }; Grid.SetRow(line, 1); Grid.SetRow(date, 2);
            var b = Plain("DiaryWeek_" + i, new Grid { Height = 146, RowDefinitions = new("*,Auto,Auto"), Children = { column, line, date } }, new Thickness(0));
            b.ClipToBounds = false; b.VerticalContentAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetName(b, Say(w));
            void Update() => readout.Text = Say(weeks.Where((_, n) => bars.Children[n].IsPointerOver).FirstOrDefault() ?? weeks.Where((_, n) => bars.Children[n].IsFocused).FirstOrDefault() ?? current);
            b.PointerEntered += (_, _) => Update(); b.PointerExited += (_, _) => Update(); b.GotFocus += (_, _) => { Update(); Dispatcher.UIThread.Post(BringIntoViewTop); }; b.LostFocus += (_, _) => Update();
            bars.Children.Add(b);
        }
        bars.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right) || e.Source is not Button f || bars.Children.IndexOf(f) is not (>= 0 and var at)) return;
            bars.Children[Math.Clamp(at + (e.Key == Key.Right ? 1 : -1), 0, bars.Children.Count - 1)].Focus(NavigationMethod.Directional); e.Handled = true;
        };
        var right = new StackPanel { Children = { readout, bars } }; Grid.SetColumn(right, 1);
        Children.Add(UiKit.Card(new Grid { ColumnDefinitions = new("230,*"), ColumnSpacing = 24, Children = { left, right } }));
    }

    // ---------------------------------------------------------------- lists

    private void AddSessions(IReadOnlyList<PlaySession> sessions, DateTimeOffset now, TimeZoneInfo zone, Dictionary<string, LibGame> games)
    {
        Children.Add(UiKit.SectionHeader(L.T("Últimas sessões")));
        var rows = new StackPanel { Name = "DiarySessions" };
        for (int i = 0; i < Math.Min(sessionsShown, sessions.Count); i++)
        {
            var s = sessions[^(i + 1)]; string when = PlayDiary.When(s.Start, now, zone);
            rows.Children.Add(Row("DiarySession_" + i, games.GetValueOrDefault(s.Key), s.Name, when, LauncherPage.PlayTimeText(s.Seconds)));
        }
        if (sessions.Count > sessionsShown) rows.Children.Add(More("BtnDiaryMore", () => { int next = sessionsShown; sessionsShown += Step; _ = RefreshAsync("DiarySession_" + next); }));
        Children.Add(ListCard(rows));
    }

    /// <summary>The same games as "Comecei e parei" of the draw, the ones stopped most recently first.</summary>
    private void AddIdle(DateTimeOffset now)
    {
        var idle = GamePicker.Group(page.PickFactsNow(), PickFrom.Stopped, now.LocalDateTime).OrderByDescending(f => f.LastPlayed).ToList();
        if (idle.Count == 0) return;
        var pick = new Button { Name = "BtnDiaryPick", Content = L.T("Sortear um deles"), FontSize = 12, Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(IlmenyxTheme.Pill) };
        AutomationProperties.SetName(pick, L.T("Sortear um deles")); pick.Click += (_, _) => PickAsked?.Invoke();
        Children.Add(Header(L.T("Jogos parados"), pick));
        var rows = new StackPanel { Name = "DiaryIdle" };
        for (int i = 0; i < Math.Min(idleShown, idle.Count); i++) rows.Children.Add(Row("DiaryIdle_" + i, idle[i].Game, idle[i].Game.Name, GamePicker.StoppedFor(idle[i], now.LocalDateTime), null));
        if (idle.Count > idleShown) rows.Children.Add(More("BtnDiaryMoreIdle", () => { int next = idleShown; idleShown += Step; _ = RefreshAsync("DiaryIdle_" + next); }));
        Children.Add(ListCard(rows));
    }

    private static Grid Header(string title, Control? action) { var g = UiKit.SectionHeader(title, action); g.Children[0].VerticalAlignment = VerticalAlignment.Center; return g; }

    private static Border ListCard(Control rows) { var card = UiKit.Card(rows); card.Padding = new Thickness(8); return card; }

    private static Button Plain(string name, Control content, Thickness padding)
    {
        var b = new Button { Name = name, Content = content, Padding = padding, Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(IlmenyxTheme.ControlRadius), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[key] = Palette.Hover;
        return b;
    }

    private static Button More(string name, Action show)
    {
        var b = new Button { Name = name, Content = L.T("Mostrar mais"), FontSize = 12, Foreground = Palette.Muted, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(b, L.T("Mostrar mais")); b.Click += (_, _) => show();
        return b;
    }

    /// <summary>Small cover, name, a note under it and a value at the right; it opens the game's page while the game is in the library.</summary>
    /// <param name="fraction">Bar before the value, or null for none.</param>
    private Button Row(string name, LibGame? game, string recorded, string? note, string? value, double? fraction = null)
    {
        string title = game?.Name ?? recorded;
        if (game is null) note = (note is null ? "" : note + " · ") + L.T("fora da biblioteca");
        var cover = new Border { Width = 72, Child = GameArt.Cover(game is null ? null : page.DiaryArt(game), title, 40) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (note is not null) text.Children.Add(new TextBlock { Text = note, FontSize = 12, Foreground = Palette.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
        var line = new Grid { ColumnDefinitions = new(fraction is null ? "Auto,*,Auto" : "Auto,2*,3*,90"), ColumnSpacing = 14, Children = { cover, text } }; Grid.SetColumn(text, 1);
        if (fraction is { } f)
        {
            var track = new Grid { ColumnDefinitions = [new(f, GridUnitType.Star), new(1 - f, GridUnitType.Star)], Height = 8, VerticalAlignment = VerticalAlignment.Center, Children = { new Border { Background = Palette.Accent, CornerRadius = new CornerRadius(4) } } };
            Grid.SetColumn(track, 2); line.Children.Add(track);
        }
        if (value is not null)
        {
            var v = new TextBlock { Text = value, FontSize = 13.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(v, fraction is null ? 2 : 3); line.Children.Add(v);
        }
        var b = Plain(name, line, new Thickness(8, 6)); b.Margin = new Thickness(0, 1);
        AutomationProperties.SetName(b, string.Join(", ", new[] { title, note, value }.OfType<string>()));
        if (title.Length > 60) ToolTip.SetTip(b, title);
        if (game is not null) b.Click += (_, _) => GameAsked?.Invoke(game);
        return b;
    }

    // ---------------------------------------------------------------- year

    private void AddYear(IReadOnlyList<PlaySession> sessions, TimeZoneInfo zone, Dictionary<string, LibGame> games)
    {
        var years = PlayDiary.Years(sessions, zone);
        int shown = year is { } y && years.Contains(y) ? y : years[0];
        string IdOf(string key) => games.GetValueOrDefault(key)?.Key ?? key;
        var names = sessions.GroupBy(s => IdOf(s.Key)).ToDictionary(g => g.Key, g => g.Last().Name);
        string NameOf(string id) => games.GetValueOrDefault(id)?.Name ?? names[id];
        var r = PlayDiary.Year(sessions, shown, IdOf, zone);
        ComboBox? box = null;
        if (years.Count > 1)
        {
            box = new ComboBox { Name = "DiaryYearBox", ItemsSource = years, SelectedItem = shown, FontSize = 12, MinWidth = 96 };
            AutomationProperties.SetName(box, L.T("Ano do resumo"));
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is int chosen && chosen != shown) { year = chosen; Refresh(); } };
        }
        Children.Add(Header(L.T($"Resumo de {shown}"), box));
        if (r.Since is { } since) Children.Add(new TextBlock { Name = "DiarySince", Text = L.T($"Desde {since.ToString("d", CultureInfo.CurrentCulture)}, quando o diário começou."), FontSize = 12.5, Foreground = Palette.Muted, Margin = new Thickness(2, -4, 2, 10), TextWrapping = TextWrapping.Wrap });
        var tiles = new Grid { Name = "DiaryYear", ColumnDefinitions = new("*,*,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 12, RowSpacing = 12, Margin = new Thickness(0, 0, 0, 12) };
        void Tile(string label, string value, string? note = null)
        {
            var tile = UiKit.StatTile(label, new TextBlock { Text = value, FontSize = 20, TextTrimming = TextTrimming.CharacterEllipsis }, note is null ? null : new TextBlock { Text = note, Foreground = Palette.Muted, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
            AutomationProperties.SetName(tile, $"{label}: {value}. {note}"); ToolTip.SetTip(tile, value + (note is null ? "" : "\n" + note)); Grid.SetColumn(tile, tiles.Children.Count % 3); Grid.SetRow(tile, tiles.Children.Count / 3); tiles.Children.Add(tile);
        }
        Tile(L.T("TEMPO JOGADO"), LauncherPage.PlayTimeText(r.Seconds));
        Tile(L.T("JOGOS"), r.Games.ToString(CultureInfo.CurrentCulture));
        Tile(L.T("DIAS EM QUE JOGOU"), r.Days.ToString(CultureInfo.CurrentCulture));
        Tile(L.T("JOGO MAIS JOGADO"), NameOf(r.Top[0].Id), LauncherPage.PlayTimeText(r.Top[0].Seconds));
        string month = CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(r.BestMonth);
        Tile(L.T("MÊS MAIS JOGADO"), char.ToUpper(month[0], CultureInfo.CurrentCulture) + month[1..], LauncherPage.PlayTimeText(r.BestMonthSeconds));
        if (r.Longest is { } l) Tile(L.T("MAIOR SESSÃO"), LauncherPage.PlayTimeText(l.Seconds), TimeZoneInfo.ConvertTime(l.Start, zone).ToString("d", CultureInfo.CurrentCulture) + " · " + NameOf(IdOf(l.Key)));
        Children.Add(tiles);
        var rows = new StackPanel { Name = "DiaryTop" };
        foreach (var (g, i) in r.Top.Select((g, i) => (g, i))) rows.Children.Add(Row("DiaryTop_" + i, games.GetValueOrDefault(g.Id), NameOf(g.Id), null, LauncherPage.PlayTimeText(g.Seconds), g.Seconds / r.Top[0].Seconds));
        Children.Add(ListCard(new StackPanel { Children = { new Border { Padding = new Thickness(8, 6, 8, 4), Child = UiKit.Label(L.T("MAIS JOGADOS")) }, rows } }));
    }
}
