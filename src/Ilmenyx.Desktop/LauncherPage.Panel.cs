// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Media.Imaging;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

/// <summary>What the panel over the game shows at once: the game, its logo when Steam left one on this PC, when this session started (null: not opened by Ilmenyx) and the time played before it.</summary>
public sealed record GamePanelInfo(LibGame Game, Bitmap? Logo, DateTimeOffset? Since, double PlayedSeconds);

/// <summary>The data behind <see cref="GamePanelWindow"/>.</summary>
public sealed partial class LauncherPage
{
    /// <summary>The game that is running now, or null.</summary>
    public GamePanelInfo? PanelInfo()
    {
        if (RunningGame is not { } g) return null;
        var gp = settings.GameProfiles.GetValueOrDefault(SettingsKey(g));
        string? id = g.IsSteam ? g.Id : gp?.ProtonGameId ?? gp?.ArtSteamId;
        return new(g, id is null ? null : GameArt.Decode(GameArt.SteamFile(steamRoot, id, GameArt.LogoName), 1280), playSince.TryGetValue(g.Key, out var since) ? since : null, gp?.PlayedSeconds ?? 0);
    }

    /// <summary>The game's window on Windows; 0 when it has none.</summary>
    public Task<nint> PanelGameWindowAsync(LibGame g) { string? exe = ExeOf(g); return Task.Run(() => WindowsGameFocus.GameWindow(g, exe)); }

    /// <summary>The same sources as the Conquistas page; null when the game has no achievements Ilmenyx can read.</summary>
    public async Task<AchievementView?> PanelAchievementsAsync(LibGame g, CancellationToken ct)
    {
        var roots = library.SteamRoots().ToList(); var gp = settings.GameProfiles.GetValueOrDefault(SettingsKey(g));
        try
        {
            return await Task.Run(async () => AchievementFiles.Find(g, gp, roots) is { } source
                && await AchievementFiles.LoadAsync(source, roots, Achievements.SteamLanguage(L.Current), ArtCache.AchievementsAsync, ct) is { Defs.Count: > 0 } view ? view : null, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return null; }
    }

    public static Task<string?> AchievementIconAsync(string appId, string file, CancellationToken ct) => ArtCache.AchievementIconAsync(appId, file, ct);
}
