// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>The images the user chooses for a game (rules in <see cref="GameCovers"/>): one for the library's cover, one for the banner, each with a preview in the shape it is shown.</summary>
public sealed partial class LauncherPage
{
    /// <summary>Key of a game whose images changed, for the pages that do not read the library.</summary>
    internal static event Action<string>? CoverChanged;

    private sealed class CoverSide(bool banner)
    {
        public readonly bool Banner = banner;
        public readonly Button File = Small(banner ? "BtnBannerFile" : "BtnCoverFile", L.T("Escolher imagem…"), banner ? L.T("Escolher a imagem do banner") : L.T("Escolher a imagem da biblioteca"));
        public readonly Button Url = Small(banner ? "BtnBannerUrl" : "BtnCoverUrl", L.T("Usar link…"), banner ? L.T("Usar link para a imagem do banner") : L.T("Usar link para a imagem da biblioteca"));
        public readonly Button Reset = Small(banner ? "BtnBannerReset" : "BtnCoverReset", L.T("Restaurar"), banner ? L.T("Restaurar a imagem do banner") : L.T("Restaurar a imagem da biblioteca"));
        public readonly TextBlock Initials = new() { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBlock State = new() { Name = banner ? "LBannerState" : "LCoverState", FontSize = 12, TextWrapping = TextWrapping.Wrap };
        public readonly Border Preview = new() { Name = banner ? "LBannerPreview" : "LCoverPreview", CornerRadius = new CornerRadius(8), ClipToBounds = true };

        private static Button Small(string name, string text, string accessible)
        {
            var b = new Button { Name = name, Content = text, FontSize = 11, Padding = new Thickness(12, 6) };
            AutomationProperties.SetName(b, accessible); return b;
        }
    }

    private readonly CoverSide[] coverSides = [new(banner: false), new(banner: true)];
    private readonly TextBlock coverStatus = new() { Name = "LCoverStatus", Foreground = Palette.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private bool coverBusy;

    /// <summary>The two editors side by side (one under the other when there is no room), under the card's title.</summary>
    private StackPanel BuildCovers()
    {
        var sides = new WrapPanel { ItemSpacing = 28, LineSpacing = 18, Margin = new Thickness(0, 6, 0, 0) /* clear of the row's focus ring */ };
        foreach (var s in coverSides)
        {
            s.File.Click += async (_, _) => await ChooseCoverFileAsync(s.Banner);
            s.Url.Click += async (_, _) => await ChooseCoverUrlAsync(s.Banner);
            s.Reset.Click += (_, _) =>
            {
                if (current is not { } g) return;
                ChangeCover(g, p => GameCovers.Set(p, s.Banner, null), s.Banner ? L.T("Imagem do banner restaurada.") : L.T("Imagem da biblioteca restaurada."));
                s.File.Focus(NavigationMethod.Directional); // this button is gone now
            };
            ToolTip.SetTip(s.File, L.T("Copia a imagem para o cache do Ilmenyx; o arquivo original não é usado nem alterado."));
            ToolTip.SetTip(s.Url, L.T("Baixa a imagem do link (só https) quando você confirma."));
            s.Preview.Child = s.Initials; AutomationProperties.SetName(s.Preview, s.Banner ? L.T("Prévia do banner") : L.T("Prévia da biblioteca"));
            sides.Children.Add(new StackPanel
            {
                Spacing = 6, MinWidth = 300 /* room for the three buttons: the other side stays put when Restaurar appears */, Children =
                {
                    new TextBlock { Text = s.Banner ? L.T("Banner") : L.T("Biblioteca"), FontSize = 13, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = s.Banner ? L.T("No alto da janela e na página do jogo") : L.T("O quadrado do jogo na lista"), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap },
                    new Viewbox { Child = s.Preview, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left },
                    s.State, new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { s.File, s.Url, s.Reset } },
                },
            });
        }
        AutomationProperties.SetLiveSetting(coverStatus, AutomationLiveSetting.Polite);
        return new StackPanel { Spacing = 10, Children = { CardTitle(Icons.Games, L.T("CAPA")), sides, new TextBlock { Text = L.T("A imagem é cortada para preencher o espaço, como na prévia."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap }, coverStatus } };
    }

    private string? OwnCover(LibGame g, bool banner) => settings.GameProfiles.TryGetValue(SettingsKey(g), out var p) ? GameCovers.Of(p, banner) : null;

    /// <summary>The image chosen for one side of the game, else that of an entry joined into it; null when there is none or its file is gone.</summary>
    private string? CoverOf(LibGame g, bool banner) => MergedOf(g).Prepend(g).Select(x => OwnCover(x, banner)).FirstOrDefault(File.Exists);

    private string CoverSummary() => current is not { } g ? "" : (OwnCover(g, banner: false), OwnCover(g, banner: true)) switch
    {
        (null, null) => L.T("Padrão"), (_, null) => L.T("Só na biblioteca"), (null, _) => L.T("Só no banner"), _ => L.T("Personalizada"),
    };

    /// <summary>Repaints the previews, what each one is and the buttons that apply.</summary>
    private void PaintCovers()
    {
        if (current is not { } g) return;
        foreach (var s in coverSides)
        {
            var art = ArtFor(g, hero: s.Banner);
            s.Preview.Background = art is null ? Palette.Hover : new ImageBrush { Source = art, Stretch = Stretch.UniformToFill };
            s.Initials.Text = GameArt.Initials(g.Name); s.Initials.IsVisible = art is null;
            s.State.Text = art is null ? L.T("Sem imagem: aparecem as iniciais") : CoverOf(g, s.Banner) is not null ? L.T("Personalizada") : DefaultArt(g, hero: s.Banner) is not null ? L.T("Arte padrão")
                : s.Banner ? L.T("Sem arte padrão: usa a imagem da biblioteca") : L.T("Sem arte padrão: usa a imagem do banner");
            s.Reset.IsVisible = OwnCover(g, s.Banner) is not null;
        }
        (coverSides[0].Preview.Width, coverSides[0].Preview.Height) = (224, 126); // 16:9, as Poster draws it
        SizeBannerPreview();
    }

    /// <summary>The banner's shape follows the window: its preview has the shape the banner has now (hidden behind the game's page, the one it will come back with).</summary>
    private void SizeBannerPreview()
    {
        double ratio = showcase ? (Bounds.Width - hero.Margin.Left - hero.Margin.Right) / hero.MinHeight : hero.Bounds.Width / hero.Bounds.Height;
        if (!double.IsFinite(ratio) || ratio <= 0) ratio = 3.6; // before the first layout
        var p = coverSides[1].Preview; p.Width = Math.Min(440, 126 * ratio); p.Height = p.Width / ratio;
    }

    private async Task ChooseCoverFileAsync(bool banner)
    {
        if (current is not { } g || owner() is not { } window) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = banner ? L.T("Escolher a imagem do banner") : L.T("Escolher a imagem da biblioteca"), AllowMultiple = false,
            FileTypeFilter = [new(L.T("Imagens")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.PNG", "*.JPG", "*.JPEG", "*.WEBP"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } local) return;
        string real = DocumentPortal.RealPath(local), source = File.Exists(real) ? real : local; // the portal alias still reads inside Flatpak
        await ApplyCoverAsync(g, banner, key => Task.Run(() => GameCovers.CopyLocal(source, GameCovers.Folder(), key)));
    }

    private async Task ChooseCoverUrlAsync(bool banner)
    {
        if (current is not { } g || owner() is not { } window) return;
        string? text = await TextInputDialog.AskAsync(window, banner ? L.T("Usar link para a imagem do banner") : L.T("Usar link para a imagem da biblioteca"), L.T("Link https:// da imagem (PNG, JPEG ou WebP, até 8 MB). O Ilmenyx baixa só quando você confirma."), "", 2048, L.T("Usar"), "LCoverUrl");
        if (string.IsNullOrWhiteSpace(text)) return;
        await ApplyCoverAsync(g, banner, key => { var url = GameCovers.ValidateUrl(text); return GameCovers.DownloadAsync(url, GameCovers.Folder(), key, lifetime); });
    }

    private async Task ApplyCoverAsync(LibGame g, bool banner, Func<string, Task<string>> make)
    {
        // The buttons stay enabled (disabling one takes the focus from it): a second image waits its turn.
        if (coverBusy) { CoverNote(L.T("Aguarde: outra imagem ainda está sendo preparada.")); return; }
        coverBusy = true; CoverNote(L.T("Preparando a capa…"));
        try
        {
            string path = await make(GameCovers.CopyKey(SettingsKey(g), banner));
            ChangeCover(g, p => GameCovers.Set(p, banner, path), banner ? L.T("Imagem do banner definida.") : L.T("Imagem da biblioteca definida."));
        }
        catch (CoverException e) { if (current?.Key == g.Key) CoverNote(L.T("Não consegui usar esta imagem: ") + e.Message, Palette.Warn); }
        finally { coverBusy = false; }
    }

    private void CoverNote(string text, IBrush? color = null) { coverStatus.Foreground = color ?? Palette.Muted; coverStatus.Text = text; }

    /// <summary>Changes the images in the game's profile, repaints everything that shows them and deletes the copies left without use.</summary>
    private void ChangeCover(LibGame g, Action<GameProfile> change, string done)
    {
        string key = SettingsKey(g);
        string?[] Paths() => [OwnCover(g, banner: false), OwnCover(g, banner: true)];
        void set(IlmenyxSettings s) { if (!s.GameProfiles.TryGetValue(key, out var p)) s.GameProfiles[key] = p = new(); change(p); }
        var before = Paths(); bool saved = Save(set) is not null; set(settings); var now = Paths();
        foreach (var path in before.Concat(now)) GameArt.Forget(path); // a new image may have the name of the old one
        if (saved) DeleteCovers(before.Except(now));
        RepaintArt(g); CoverChanged?.Invoke(g.Key);
        if (current?.Key == g.Key) CoverNote(done);
    }

    /// <summary>Only the copies Ilmenyx made, never a file somewhere else.</summary>
    private static void DeleteCovers(IEnumerable<string?> paths)
    {
        foreach (var path in paths.Distinct())
            try { if (path is not null && Path.GetDirectoryName(path) == GameCovers.Folder()) File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The art of a game changed: repaints the library and, if it is the selected one, the banner and the game's page. The covers are made again, so the focus goes back to the same one.</summary>
    private void RepaintArt(LibGame g)
    {
        string? focused = Tiles().FirstOrDefault(b => b.IsFocused)?.Name;
        if (current?.Key == g.Key) Select(current);
        if (showcase || current?.Key != g.Key) Filter(); // outside the games window Select already rebuilds the list
        if (focused is not null) Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Window) Tiles().FirstOrDefault(b => b.Name == focused)?.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Loaded);
    }
}
