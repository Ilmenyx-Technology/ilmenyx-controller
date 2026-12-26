// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>Collections of the library (rules in <see cref="GameCollections"/>): filter chips, the menu of a cover, the favourite button and the Coleções row of the game's page; and the games of "O que jogar hoje?".</summary>
public sealed partial class LauncherPage
{
    private readonly Button favorite = UiKit.IconButton("BtnFavorite", Icons.HeartOutline, L.T("Pôr nos Favoritos"), 42);
    private readonly Button pickButton = new()
    {
        Name = "BtnPick", FontSize = 12, Padding = new Thickness(14, 7), VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(IlmenyxTheme.Pill), Margin = new Thickness(0, 0, 8, 0),
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { UiKit.Icon(Icons.Dice, 14, Palette.Muted), new TextBlock { Text = L.T("O que jogar hoje?") } } },
    };
    /// <summary>"O que jogar hoje?" was pressed; the window draws it (<see cref="PickView"/>).</summary>
    internal event Action? PickAsked;
    internal void FocusPick() => pickButton.Focus(NavigationMethod.Directional);

    private readonly StackPanel collectionRows = new() { Name = "LCollectionRows", Spacing = 6 };
    private readonly TextBox collectionName = new() { Name = "LCollectionName", MaxLength = GameCollections.MaxName, PlaceholderText = L.T("Nome da nova coleção") };
    private readonly Button collectionSave = new() { Name = "BtnCollectionSave", Content = L.T("Criar coleção"), FontSize = 12, Padding = new Thickness(14, 7) };
    private readonly Button collectionCancel = new() { Name = "BtnCollectionCancel", Content = L.T("Cancelar"), FontSize = 12, Padding = new Thickness(14, 7), IsVisible = false };
    private readonly TextBlock collectionProblem = new() { Name = "LCollectionProblem", Foreground = Palette.Warn, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private string? renaming; private string rowsShown = "";

    private void BuildCollections()
    {
        GlassStyle(favorite); favorite.Padding = new Thickness(0);
        favorite.Click += (_, _) => { if (current is { } g) SetInCollection(g, GameCollections.Favorites, !InCollection(g, GameCollections.Favorites)); };
        pickButton.Click += (_, _) => PickAsked?.Invoke();
        AutomationProperties.SetName(pickButton, L.T("O que jogar hoje?")); ToolTip.SetTip(pickButton, L.T("Sorteia um jogo da sua biblioteca"));
        AutomationProperties.SetLiveSetting(collectionProblem, AutomationLiveSetting.Assertive);
        collectionSave.Click += (_, _) => SaveCollectionName();
        collectionCancel.Click += (_, _) => { StartNaming(null); collectionName.Focus(); };
        collectionName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { SaveCollectionName(); e.Handled = true; }
            else if (e.Key == Key.Escape && renaming is not null) { StartNaming(null); e.Handled = true; }
        };
        StartNaming(null);
    }

    // ---------------------------------------------------------------- what the lists hold

    private IReadOnlyList<string> KeysOf(LibGame g) => [g.Key, .. MergedOf(g).Select(m => m.Key)];
    private bool InCollection(LibGame g, string id) => GameCollections.Has(settings, id, KeysOf(g));

    internal IReadOnlyList<GameCollection> SofaCollections() => GameCollections.All(settings);
    /// <summary>The games of a collection that are in the library now, in the order they were put there.</summary>
    internal IReadOnlyList<LibGame> SofaCollection(string id) => GamesIn(id, Visible());
    private IReadOnlyList<LibGame> GamesIn(string id, IEnumerable<LibGame> from) => GameCollections.All(settings).FirstOrDefault(c => c.Id == id) is { } c ? GameCollections.GamesIn(c, from, KeysOf) : [];

    /// <summary>Saves a change of the collections and repaints what shows them.</summary>
    private void ChangeCollections(Action<IlmenyxSettings> change)
    {
        if (Save(change) is { } fresh) settings.Collections = fresh.Collections; else change(settings);
        Filter(); ShowCollections();
    }

    private void SetInCollection(LibGame g, string id, bool on) => ChangeCollections(s => GameCollections.Set(s, id, KeysOf(g), on));

    /// <summary>Creates (with the game in it) or renames. Returns the problem with the name, or null.</summary>
    private string? NameCollection(string? name, LibGame? g, string? id = null)
    {
        if (GameCollections.NameProblem(settings, name, id) is { } early) return early;
        string? problem = null;
        ChangeCollections(s => problem = id is null ? GameCollections.Create(s, name, g is null ? null : KeysOf(g)) : GameCollections.Rename(s, id, name));
        return problem;
    }

    // ---------------------------------------------------------------- chips

    /// <summary>The chips after the fixed filters: one per collection with a game on screen, and Não terminados while something is finished and something is not.</summary>
    private void SyncCollectionChips()
    {
        var visible = Visible(); var want = new List<(LibFilter Filter, string Label)>();
        foreach (var c in GameCollections.All(settings))
        {
            int n = GameCollections.GamesIn(c, visible, KeysOf).Count;
            if (n > 0) want.Add((new(GameFilter.Collection, c.Id), GameCollections.NameOf(c)));
            if (c.Id == GameCollections.Finished && n > 0 && n < visible.Count) want.Add((GameFilter.Unfinished, L.T("Não terminados")));
        }
        var have = chips.Children.OfType<ToggleButton>().Where(IsCollectionChip).ToList();
        if (have.Select(c => ((LibFilter)c.Tag!, ChipLabel(c))).SequenceEqual(want)) return;
        chips.Children.RemoveAll(have);
        foreach (var (f, label) in want) chips.Children.Add(FilterChip(f, label));
    }

    private static bool IsCollectionChip(ToggleButton c) => c.Tag is LibFilter { Kind: GameFilter.Collection or GameFilter.Unfinished };
    private static string ChipLabel(ToggleButton c) => (c.Content as TextBlock)?.Text ?? (string)c.Content!;

    // ---------------------------------------------------------------- menu of a cover

    /// <summary>Right button, menu key or Shift+F10 on a cover: tick the collections of that game, or change its image.</summary>
    private void ShowCollectionMenu(Button cover, LibGame g, bool atPointer)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Add(string name, string text, Action click, bool? on = null)
        {
            var item = new MenuItem { Name = name, Header = new TextBlock { Text = text } }; // a plain string would take "_" for an access key
            if (on is { } ticked) { item.ToggleType = MenuItemToggleType.CheckBox; item.IsChecked = ticked; }
            AutomationProperties.SetName(item, text);
            item.Click += (_, _) => click(); menu.Items.Add(item);
        }
        foreach (var c in GameCollections.All(settings))
        {
            bool on = InCollection(g, c.Id);
            Add("MenuCollection_" + c.Id, GameCollections.NameOf(c), () => { SetInCollection(g, c.Id, !on); Back(); }, on);
        }
        menu.Items.Add(new Separator());
        Add("MenuCollectionNew", L.T("Nova coleção…"), () => _ = NewCollectionAsync());
        menu.Items.Add(new Separator());
        Add("MenuCoverImage", L.T("Trocar imagem…"), () => { Select(g); OpenHub(); GoTo(hubItems.First(i => i.Id == "cover")); });
        menu.ShowAt(cover, atPointer);

        // The covers were made again: the focus goes to the same game, or to the chosen one when it left the filter.
        void Back() => Dispatcher.UIThread.Post(() => { if (posters.Children.OfType<Button>().Any(b => b.Name == "LGame_" + SafeName(g.Key))) FocusTile(g, directional: !atPointer); else FocusCover(); }, DispatcherPriority.Loaded);
        async Task NewCollectionAsync()
        {
            if (owner() is not { } window) return;
            string label = L.T("Nome da nova coleção"), text = "";
            while (await TextInputDialog.AskAsync(window, L.T("Nova coleção"), label, text, GameCollections.MaxName, L.T("Criar coleção"), "LCollectionNew") is { } name)
            {
                if (NameCollection(name, g) is not { } problem) break;
                label = problem; text = name;
            }
            Back();
        }
    }

    // ---------------------------------------------------------------- favourite button, row of the game's page

    /// <summary>Repaints the heart and the Coleções row for the selected game.</summary>
    private void ShowCollections()
    {
        if (!showcase || current is not { } g) return;
        bool fav = InCollection(g, GameCollections.Favorites);
        UiKit.SetAction(favorite, fav ? Icons.Heart : Icons.HeartOutline, fav ? L.T("Tirar dos Favoritos") : L.T("Pôr nos Favoritos"));
        ((Avalonia.Controls.Shapes.Path)favorite.Content!).Fill = Palette.Fg;
        var all = GameCollections.All(settings); string shape = string.Join("\n", all.Select(c => c.Id + GameCollections.NameOf(c)));
        if (shape != rowsShown) { rowsShown = shape; collectionRows.Children.Clear(); foreach (var c in all) collectionRows.Children.Add(CollectionRow(c)); }
        bool was = loading; loading = true;
        foreach (var box in collectionRows.Children.OfType<Grid>().SelectMany(r => r.Children.OfType<CheckBox>())) box.IsChecked = InCollection(g, (string)box.Tag!);
        loading = was;
        RefreshHub();
    }

    private Control CollectionRow(GameCollection c)
    {
        string name = GameCollections.NameOf(c);
        var box = new CheckBox { Name = "LCollection_" + c.Id, Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }, Tag = c.Id };
        AutomationProperties.SetName(box, name);
        box.IsCheckedChanged += (_, _) => { if (!loading && current is { } g) SetInCollection(g, c.Id, box.IsChecked == true); };
        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8, Children = { box } };
        if (GameCollections.IsFixed(c.Id)) return row;
        Button Small(string id, string text, string accessible, int column)
        {
            var b = new Button { Name = id + c.Id, Content = text, FontSize = 11, Padding = new Thickness(12, 6), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, accessible); Grid.SetColumn(b, column); row.Children.Add(b); return b;
        }
        Small("BtnCollectionRename_", L.T("Renomear"), L.T($"Renomear a coleção {name}"), 1).Click += (_, _) => { StartNaming(c.Id, name); collectionName.Focus(); collectionName.SelectAll(); ShowNaming(); };
        Small("BtnCollectionDelete_", L.T("Excluir"), L.T($"Excluir a coleção {name}"), 2).Click += async (_, _) =>
        {
            if (owner() is not { } window || !await ConfirmDialog.AskAsync(window, L.T("Excluir coleção"), L.T($"Excluir a coleção “{name}”?\n\nOs jogos continuam na biblioteca."), L.T("Excluir"), L.T("Cancelar"))) return;
            if (renaming == c.Id) StartNaming(null);
            ChangeCollections(s => GameCollections.Delete(s, c.Id));
            Dispatcher.UIThread.Post(() => collectionRows.Children.OfType<Grid>().SelectMany(r => r.Children.OfType<CheckBox>()).LastOrDefault()?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
        };
        return row;
    }

    /// <summary>The name field makes a new collection, or renames <paramref name="id"/> until it is saved or cancelled.</summary>
    private void StartNaming(string? id, string name = "")
    {
        renaming = id; collectionName.Text = name; collectionProblem.IsVisible = false;
        collectionSave.Content = id is null ? L.T("Criar coleção") : L.T("Salvar"); collectionCancel.IsVisible = id is not null;
        AutomationProperties.SetName(collectionName, id is null ? L.T("Nome da nova coleção") : L.T("Novo nome da coleção"));
    }

    private void SaveCollectionName()
    {
        string? problem = NameCollection(collectionName.Text, current, renaming);
        if (problem is null) StartNaming(null);
        collectionProblem.Text = problem ?? ""; collectionProblem.IsVisible = problem is not null;
        if (collectionSave.IsFocused || problem is not null) collectionName.Focus();
        ShowNaming();
    }
    /// <summary>The field may sit at the bottom of a long list: its message and buttons must be seen too.</summary>
    private void ShowNaming() => Dispatcher.UIThread.Post(() => collectionSave.BringIntoView(new Rect(0, 0, collectionSave.Bounds.Width, collectionSave.Bounds.Height + 16)), DispatcherPriority.Loaded);

    private string CollectionsSummary() => current is { } g && GameCollections.All(settings).Where(c => InCollection(g, c.Id)).Select(GameCollections.NameOf).ToList() is { Count: > 0 } names ? string.Join(", ", names) : L.T("Nenhuma");

    // ---------------------------------------------------------------- "O que jogar hoje?"

    /// <summary>Every game the draw may look at: in the library and not hidden, even while the hidden ones are being shown.</summary>
    internal IReadOnlyList<PickFacts> PickFactsNow()
    {
        var hidden = HiddenKeys();
        return Visible().Where(g => !hidden.Contains(g.Key)).Select(g => new PickFacts(g, InCollection(g, GameCollections.Queue), InCollection(g, GameCollections.Finished), SofaStateOf(g) != SofaState.Idle,
            LastPlayedOf(g), KeysOf(g).Sum(k => settings.GameProfiles.GetValueOrDefault(k)?.PlayedSeconds ?? 0))).ToList();
    }
}
