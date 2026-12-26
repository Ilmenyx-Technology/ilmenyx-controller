// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Library filter chips of the games-only window. Recent = games Ilmenyx recorded a last-played time for (newest first); Unfinished = not in the finished collection.</summary>
public enum GameFilter { All, Steam, Windows, Linux, Recent, Controller, Unfinished, Collection }

/// <summary>One filter chip: a fixed filter, or one of the user's collections (its id).</summary>
public readonly record struct LibFilter(GameFilter Kind, string? Collection = null)
{
    public static implicit operator LibFilter(GameFilter kind) => new(kind);
    public override string ToString() => Collection is null ? Kind.ToString() : "Collection_" + Collection;
}

public static class GameFilters
{
    /// <summary>Steam library entries; Windows programs run with Proton/Wine; everything else (menu entries, native programs added by hand) is Linux.</summary>
    public static GameFilter Of(LibGame g) => g.IsSteam ? GameFilter.Steam : g.IsWindowsManual || g.Kind?.StartsWith("Windows", StringComparison.Ordinal) == true ? GameFilter.Windows : GameFilter.Linux;

    /// <param name="usesController">ControllerCover.Qualifies for the game; only the Controle filter needs it.</param>
    /// <param name="lastPlayed">Last-played time of a game (null = never recorded); only the Recent filter needs it.</param>
    public static bool Matches(LibGame g, GameFilter filter, Func<LibGame, DateTimeOffset?>? lastPlayed = null, Func<LibGame, bool>? usesController = null) =>
        filter == GameFilter.All || (filter == GameFilter.Recent ? lastPlayed?.Invoke(g) is not null : filter == GameFilter.Controller ? usesController?.Invoke(g) == true : Of(g) == filter);

    /// <summary>The game played most recently (the window opens on it); null when none has a recorded time.</summary>
    public static LibGame? MostRecent(IEnumerable<LibGame> games, Func<LibGame, DateTimeOffset?> lastPlayed) =>
        games.Select(g => (g, at: lastPlayed(g))).Where(x => x.at is not null).OrderByDescending(x => x.at).Select(x => x.g).FirstOrDefault();
}
