// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;

namespace Ilmenyx.Core;

/// <summary>Pure rules of the couch mode (full screen, driven by a pad): what the rows hold, how the selection moves and what the search finds. The view only draws the result.</summary>
public static class SofaLogic
{
    /// <summary>"Continuar jogando": the games with a recorded time, newest first.</summary>
    public static IReadOnlyList<LibGame> Continue(IEnumerable<LibGame> games, Func<LibGame, DateTimeOffset?> lastPlayed) =>
        games.Select(g => (g, at: lastPlayed(g))).Where(x => x.at is not null).OrderByDescending(x => x.at).Select(x => x.g).ToList();

    /// <summary>Next index in a grid of covers (one row: <paramref name="columns"/> = count). Null when Up leaves by the first row or Left by the first column of a grid; the ends otherwise hold the selection.</summary>
    public static int? Move(PadNav a, int index, int count, int columns)
    {
        if (count <= 0) return null;
        columns = Math.Max(1, columns);
        switch (a)
        {
            case PadNav.Up: return index < columns ? null : index - columns;
            case PadNav.Down: return index / columns == (count - 1) / columns ? index : Math.Min(index + columns, count - 1); // a shorter last row: its last cover
            case PadNav.Left: return index % columns == 0 && columns < count ? null : Math.Max(0, index - 1);
            case PadNav.Right: return Math.Min(count - 1, index + 1);
            default: return index;
        }
    }

    /// <summary>First visible line (row of the grid, or cover of a row) so that <paramref name="line"/> is on screen, moving as little as possible.</summary>
    public static int Scroll(int line, int first, int fit, int lines) => Math.Clamp(Math.Clamp(first, line - Math.Max(1, fit) + 1, line), 0, Math.Max(0, lines - Math.Max(1, fit)));

    /// <summary>Covers (or cards of a collection) per line and their width for the shelf: as close to the wanted width as the space allows, 31 px apart.</summary>
    public static (int Columns, double Cover) Shelf(double width, double want = 222)
    {
        int n = Math.Max(1, (int)Math.Round((width + ShelfGap) / (want + ShelfGap)));
        return (n, Math.Floor((width - (n - 1) * ShelfGap) / n));
    }
    public const double ShelfGap = 31;

    /// <summary>Name search of the on-screen keyboard, which has no accents or symbols: "pokemon" finds "Pokémon" and "half life" finds "Half-Life".</summary>
    public static bool Matches(string name, string query) =>
        query.Trim().Length == 0 || CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols) >= 0;

    // ---- on-screen keyboard: six columns of letters and digits, then one row of four actions ----
    public const string Keys = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    public const int KeyColumns = 6, KeySpace = 36, KeyErase = 37, KeyClear = 38, KeyDone = 39;

    /// <summary>Next key; null when Right leaves the keyboard towards the covers.</summary>
    public static int? MoveKey(PadNav a, int key)
    {
        if (key >= KeySpace)
            return a switch { PadNav.Up => Keys.Length - KeyColumns + (key - KeySpace) * 5 / 3, PadNav.Left => Math.Max(KeySpace, key - 1), PadNav.Right => key == KeyDone ? null : key + 1, _ => key };
        int col = key % KeyColumns;
        return a switch
        {
            PadNav.Up => key < KeyColumns ? key : key - KeyColumns,
            PadNav.Down => key + KeyColumns < Keys.Length ? key + KeyColumns : KeySpace + col * 4 / KeyColumns,
            PadNav.Left => col == 0 ? key : key - 1,
            PadNav.Right => col == KeyColumns - 1 ? null : key + 1,
            _ => key,
        };
    }

    /// <summary>Calendar days on this PC since <paramref name="at"/>; a date in the future counts as today.</summary>
    public static int DaysAgo(DateTimeOffset at, DateTime now) => Math.Max(0, (now.Date - at.LocalDateTime.Date).Days);

    /// <summary>"Jogado há 3 dias", by calendar days on this PC; null when never recorded.</summary>
    public static string? PlayedAgo(DateTimeOffset? at, DateTime now)
    {
        if (at is not { } t) return null;
        int days = DaysAgo(t, now);
        return days switch
        {
            0 => L.T("Jogado hoje"), 1 => L.T("Jogado ontem"),
            < 14 => L.T($"Jogado há {days} dias"), < 60 => L.T($"Jogado há {days / 7} semanas"),
            < 730 => L.T($"Jogado há {days / 30} meses"), _ => L.T($"Jogado há {days / 365} anos"),
        };
    }

    /// <summary>"37 h jogadas"; null under a minute (nothing worth saying).</summary>
    public static string? Played(double seconds)
    {
        int minutes = (int)(seconds / 60);
        return minutes < 1 ? null : minutes < 60 ? L.T($"{minutes} min de jogo") : L.T($"{minutes / 60} h de jogo");
    }
}
