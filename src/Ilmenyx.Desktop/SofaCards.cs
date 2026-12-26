// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <param name="Id">The collection; null is "O que jogar hoje?".</param>
/// <param name="Note">Second line of the card.</param>
internal sealed record SofaCard(string? Id, string Name, string Note, string Icon, IReadOnlyList<LibGame> Games);

/// <summary>Coleções of the couch mode: a grid of large cards, each with up to four covers of its games, a name and a count.
/// shortcut: every card exists at once (four small pictures each); draw only the rows on screen, like <see cref="SofaCovers"/>, if someone keeps hundreds of collections.</summary>
internal sealed class SofaCards : Panel
{
    private const double Art = 236, Text = 100, Height_ = Art + Text;
    private sealed record Cell(Button Button, Border Ring, Grid Body);

    private readonly LauncherPage page;
    private readonly Canvas track = new();
    private readonly List<Cell> cells = []; private readonly List<Bitmap> pictures = [];
    private IReadOnlyList<SofaCard> items = [];
    private int first, columns = 1, generation; private double width;

    public event Action<int>? Picked;
    public int Selected { get; private set; }
    public SofaCard? Current => Selected < items.Count ? items[Selected] : null;
    public double PixelScale { get; set; } = 1;

    public SofaCards(LauncherPage page) { this.page = page; Children.Add(track); SizeChanged += (_, _) => Arrange_(true); }

    public void Show(IReadOnlyList<SofaCard> list)
    {
        string? id = Current?.Id; Clear(); items = list; width = 0;
        Selected = Math.Max(0, list.ToList().FindIndex(c => c.Id == id)); Arrange_(true);
    }

    public void Clear()
    {
        generation++; track.Children.Clear(); cells.Clear(); items = [];
        foreach (var p in pictures) p.Dispose(); pictures.Clear();
    }

    public void Choose(int i) { Selected = i; Arrange_(false); }
    public bool Move(PadNav a) { if (SofaLogic.Move(a, Selected, items.Count, columns) is not { } n || n == Selected) return false; Choose(n); return true; }

    private void Arrange_(bool jump)
    {
        double w = Bounds.Width - 2 * SofaView.Side, h = Bounds.Height - Top; if (w <= 0 || h <= 0 || items.Count == 0) return;
        var (n, card) = SofaLogic.Shelf(w, 560); double pitch = Height_ + SofaLogic.ShelfGap;
        if (card != width)
        {
            columns = n; width = card; var kept = items; Clear(); items = kept;
            for (int i = 0; i < items.Count; i++)
            {
                var c = Make(i); cells.Add(c); track.Children.Add(c.Button);
                Canvas.SetLeft(c.Button, i % n * (card + SofaLogic.ShelfGap)); Canvas.SetTop(c.Button, i / n * pitch);
            }
        }
        first = SofaLogic.Scroll(Selected / n, first, Math.Max(1, (int)((h + SofaLogic.ShelfGap) / pitch)), (items.Count + n - 1) / n);
        track.Transitions = jump ? null : [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }];
        track.RenderTransform = TransformOperations.Parse(string.Create(CultureInfo.InvariantCulture, $"translate({SofaView.Side}px,{Top - first * pitch}px)"));
        for (int i = 0; i < cells.Count; i++)
        {
            bool on = i == Selected; cells[i].Ring.Opacity = on ? 1 : 0; cells[i].Button.ZIndex = on ? 1 : 0;
            cells[i].Body.RenderTransform = TransformOperations.Parse(on ? "scale(1.02)" : "scale(1)");
        }
    }
    private const double Top = 26;

    private Cell Make(int i)
    {
        var item = items[i]; bool draw = item.Id is null; var shown = item.Games.Take(4).ToList();
        var mosaic = new UniformGrid { Rows = 1, Columns = Math.Max(1, shown.Count), Opacity = draw ? 0.22 : 1 };
        foreach (var g in shown) mosaic.Children.Add(Cover(g, width / shown.Count, shown.Count == 1));
        var art = new Panel { Height = Art, VerticalAlignment = VerticalAlignment.Top, Background = Palette.Hover, Children = { mosaic } };
        if (draw || shown.Count == 0) { var icon = UiKit.Icon(item.Icon, draw ? 104 : 84, draw ? Palette.Fg : Palette.Muted); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.Opacity = draw ? 1 : 0.5; art.Children.Add(icon); }
        var name = SofaView.Text(null, 27, FontWeight.SemiBold, Palette.Fg, item.Name); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var note = SofaView.Text(null, 21, FontWeight.Normal, Palette.Muted, item.Note); note.TextTrimming = TextTrimming.CharacterEllipsis;
        var face = new Border
        {
            CornerRadius = new CornerRadius(18), ClipToBounds = true, Background = Palette.Card,
            Child = new Panel { Children = { art, new StackPanel { Height = Text, VerticalAlignment = VerticalAlignment.Bottom, Spacing = 2, Margin = new Thickness(24, 0), Children = { new Border { Height = 15 }, name, note } } } },
        };
        var ring = new Border { BorderBrush = Palette.Fg, BorderThickness = new Thickness(5), Margin = new Thickness(-10), CornerRadius = new CornerRadius(28), IsHitTestVisible = false, Opacity = 0, Transitions = [SofaView.Fade()] };
        var body = new Grid { Width = width, Height = Height_, Children = { ring, face }, RenderTransformOrigin = RelativePoint.Center, RenderTransform = TransformOperations.Parse("scale(1)"), Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = IlmenyxTheme.Fast, Easing = IlmenyxTheme.Premium }] };
        var button = SofaView.Bare("SofaCard_" + (item.Id ?? "pick"), body, () => Picked?.Invoke(i));
        AutomationProperties.SetName(button, item.Name + ", " + item.Note);
        return new(button, ring, body);
    }

    /// <param name="alone">The only game: its wide picture fills the card.</param>
    private Border Cover(LibGame g, double w, bool alone)
    {
        var box = new Border { Background = Palette.Card, Child = new TextBlock { Text = GameArt.Initials(g.Name), FontSize = 52, FontWeight = FontWeight.Bold, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        _ = LoadAsync(); return box;

        async Task LoadAsync()
        {
            int gen = generation; var (path, portrait) = alone && page.SofaHero(g) is { } wide ? (wide, true) : page.SofaCover(g);
            if (path is null) return;
            int pixels = (int)Math.Clamp(Math.Max(w, portrait ? 0 : Art * 2.2) * PixelScale * 1.1, 120, 900);
            var b = await Task.Run(() => GameArt.Decode(path, pixels)); if (b is null) return;
            if (gen != generation) { b.Dispose(); return; }
            pictures.Add(b); box.Child = null; box.Background = new ImageBrush { Source = b, Stretch = Stretch.UniformToFill };
        }
    }
}
