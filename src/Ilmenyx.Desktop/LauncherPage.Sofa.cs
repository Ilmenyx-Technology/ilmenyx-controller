// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

internal enum SofaState { Idle, Opening, Running }

/// <summary>What the couch mode (<see cref="SofaView"/>) reads from the library page and asks it to do. The page stays the only owner of the games, their profiles and the launch.</summary>
public sealed partial class LauncherPage
{
    /// <summary>A launch started, opened or ended (button texts).</summary>
    internal event Action? SofaStateChanged;
    /// <summary>The list, the covers or the play times changed.</summary>
    internal event Action? SofaLibraryChanged;

    internal IReadOnlyList<LibGame> SofaGames() => Visible();
    internal LibGame? SofaCurrent => current;
    /// <summary>The page's own words for an empty library ("Procurando seus jogos…", none found, all hidden).</summary>
    internal string SofaLibraryText => count.Text ?? "";
    /// <summary>The page's status line: launch progress, warnings and errors.</summary>
    internal TextBlock SofaStatus => status;

    /// <summary>The filter chips of the library that apply now, in its order and under its rules (Recentes and Controle only with some game in them).</summary>
    internal IReadOnlyList<(LibFilter Filter, string Label)> SofaFilters() =>
        [.. chips.Children.OfType<ToggleButton>().Where(c => c.IsVisible).Select(c => ((LibFilter)c.Tag!, ChipLabel(c)))];

    internal IReadOnlyList<LibGame> SofaFiltered(LibFilter f, string query) => InFilter(Visible().Where(g => SofaLogic.Matches(g.Name, query)), f);

    internal DateTimeOffset? SofaLastPlayed(LibGame g) => LastPlayedOf(g);
    internal double SofaPlayedSeconds(LibGame g) => settings.GameProfiles.GetValueOrDefault(SettingsKey(g))?.PlayedSeconds ?? 0;
    internal Task<(int Got, int Total)?> SofaAchievementsAsync(LibGame g) => ReadAchievementSummaryAsync(g, settings.GameProfiles.GetValueOrDefault(SettingsKey(g)));

    /// <summary>Files of the game's art: the vertical cover (Portrait false: only a wide image exists), the wide picture and the logo. The view decodes and frees them.</summary>
    internal (string? Path, bool Portrait) SofaCover(LibGame g)
    {
        if (OwnArt(g, banner: false) is { } own) return (own, false);
        return GameArt.SteamFile(steamRoot, ArtId(g), GameArt.PortraitNames) is { } portrait ? (portrait, true) : (GameArt.SteamFile(steamRoot, ArtId(g), GameArt.HeaderNames) ?? DownloadedArt(g) ?? CoverOf(g, banner: true), false);
    }
    internal string? SofaHero(LibGame g) => OwnArt(g, banner: true) ?? GameArt.SteamFile(steamRoot, ArtId(g), [GameArt.HeroName, .. GameArt.HeaderNames, .. GameArt.PortraitNames]) ?? DownloadedArt(g) ?? CoverOf(g, banner: false);
    internal string? SofaLogo(LibGame g) => GameArt.SteamFile(steamRoot, ArtId(g), GameArt.LogoName);

    private string? OwnArt(LibGame g, bool banner)
    {
        if (CoverOf(g, banner) is { } cover) return cover;
        if (g.Store != "Linux") return null;
        if (nativeArt.Cached(g.Id) is { } shot) return shot;
        FetchNativeArtLater(g); return null;
    }
    private string ArtId(LibGame g) => g.IsSteam ? g.Id : g.Store == "Manual" && settings.GameProfiles.GetValueOrDefault(SettingsKey(g)) is { } p ? p.ProtonGameId ?? p.ArtSteamId ?? "" : "";
    private string? DownloadedArt(LibGame g) => g.Store == "Manual" && ArtId(g) is { Length: > 0 } id ? ArtCache.CachedArt(id) : null;

    internal SofaState SofaStateOf(LibGame g) => running.Contains(g.Key) ? SofaState.Running : following.ContainsKey(g.Key) ? SofaState.Opening : SofaState.Idle;

    /// <summary>Jogar through the page's own path (selection, missing-component warning and the rest). A game already open comes to the front instead, where the system allows it.</summary>
    internal async Task SofaPlayAsync(LibGame g)
    {
        switch (SofaStateOf(g))
        {
            case SofaState.Opening: return;
            case SofaState.Running when OperatingSystem.IsWindows():
                string? exe = ExeOf(g);
                if (!await Task.Run(() => WindowsGameFocus.GiveBack(WindowsGameFocus.GameWindow(g, exe)))) status.Text = L.T($"Não consegui trazer {g.Name} para a frente. Use Alt+Tab.");
                return;
            case SofaState.Running: return;
        }
        await PlayByKeyAsync(g.Key);
    }
}
