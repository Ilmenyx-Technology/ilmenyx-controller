// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ilmenyx.Core;

/// <summary>A list of games the user keeps. <see cref="Games"/> holds <see cref="LibGame.Key"/>s in the order they came in; a game that is not installed now stays in it.</summary>
public sealed class GameCollection
{
    public string Id { get; set; } = "";
    /// <summary>Name the user gave; empty in the three fixed ones, whose name follows the language (<see cref="GameCollections.NameOf"/>).</summary>
    public string Name { get; set; } = "";
    public List<string> Games { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
}

/// <summary>
/// Rules of the collections, over the settings: three fixed ones that always exist (written only once they hold a game) and the user's own.
/// Every method that takes the keys of a game expects the shown entry first, then the entries joined into it, so a joined game counts as one.
/// </summary>
public static class GameCollections
{
    public const string Favorites = "favorites", Queue = "queue", Finished = "finished";
    public const int MaxName = 40;
    private static readonly string[] Fixed = [Favorites, Queue, Finished];

    public static bool IsFixed(string id) => Fixed.Contains(id);
    public static string NameOf(GameCollection c) => c.Id switch { Favorites => L.T("Favoritos"), Queue => L.T("Na fila"), Finished => L.T("Terminados"), _ => c.Name };

    /// <summary>The fixed ones, then the user's in the order they were created.</summary>
    public static IReadOnlyList<GameCollection> All(IlmenyxSettings s) =>
        [.. Fixed.Select(id => Find(s, id) ?? new GameCollection { Id = id }), .. s.Collections.Where(c => !IsFixed(c.Id))];

    private static GameCollection? Find(IlmenyxSettings s, string id) => s.Collections.FirstOrDefault(c => c.Id == id);

    public static bool Has(IlmenyxSettings s, string id, IReadOnlyList<string> game) => Find(s, id) is { } c && c.Games.Any(game.Contains);

    /// <summary>Puts a game in a collection or takes it out. Finished and queued exclude each other.</summary>
    public static void Set(IlmenyxSettings s, string id, IReadOnlyList<string> game, bool on)
    {
        var c = Find(s, id);
        if (!on) { c?.Games.RemoveAll(game.Contains); return; }
        if (c is null) { if (!IsFixed(id)) return; s.Collections.Add(c = new() { Id = id }); } // deleted meanwhile in another window
        if (!c.Games.Any(game.Contains)) c.Games.Add(game[0]);
        if (id == Finished) Set(s, Queue, game, false); else if (id == Queue) Set(s, Finished, game, false);
    }

    /// <summary>What is wrong with a name, or null. <paramref name="id"/>: the collection being renamed (its own name is not a repetition).</summary>
    public static string? NameProblem(IlmenyxSettings s, string? name, string? id = null)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0) return L.T("Digite um nome para a coleção.");
        if (name.Length > MaxName) return L.T($"Use até {MaxName} caracteres.");
        return All(s).Any(c => c.Id != id && string.Equals(NameOf(c), name, StringComparison.CurrentCultureIgnoreCase)) ? L.T("Já existe uma coleção com esse nome.") : null;
    }

    /// <summary>Creates a collection, with a game in it when given. Returns the problem with the name, or null.</summary>
    public static string? Create(IlmenyxSettings s, string? name, IReadOnlyList<string>? game = null)
    {
        if (NameProblem(s, name) is { } problem) return problem;
        s.Collections.Add(new() { Id = Guid.NewGuid().ToString("N"), Name = name!.Trim(), Games = game is null ? [] : [game[0]] });
        return null;
    }

    public static string? Rename(IlmenyxSettings s, string id, string? name)
    {
        if (IsFixed(id) || Find(s, id) is not { } c) return null;
        if (NameProblem(s, name, id) is { } problem) return problem;
        c.Name = name!.Trim(); return null;
    }

    /// <summary>Deletes a collection of the user; the games are not touched.</summary>
    public static void Delete(IlmenyxSettings s, string id) { if (!IsFixed(id)) s.Collections.RemoveAll(c => c.Id == id); }

    /// <summary>The program of a hand-added game moved: its key changes in place.</summary>
    public static void Rekey(IlmenyxSettings s, string from, string to)
    {
        foreach (var c in s.Collections)
            if (c.Games.IndexOf(from) is >= 0 and var i) { if (c.Games.Contains(to)) c.Games.RemoveAt(i); else c.Games[i] = to; }
    }

    /// <summary>A hand-added game was removed from the library.</summary>
    public static void Forget(IlmenyxSettings s, string key) { foreach (var c in s.Collections) c.Games.RemoveAll(k => k == key); }

    /// <summary>The games of a collection among <paramref name="shown"/>, in the order they came in.</summary>
    /// <param name="keys">Keys of a game: its own, then those of the entries joined into it.</param>
    public static IReadOnlyList<LibGame> GamesIn(GameCollection c, IEnumerable<LibGame> shown, Func<LibGame, IReadOnlyList<string>> keys)
    {
        var at = new Dictionary<string, int>(); for (int i = 0; i < c.Games.Count; i++) at.TryAdd(c.Games[i], i);
        return at.Count == 0 ? [] : shown.Select(g => (g, i: keys(g).Min(k => at.TryGetValue(k, out int n) ? n : int.MaxValue))).Where(x => x.i < int.MaxValue).OrderBy(x => x.i).Select(x => x.g).ToList();
    }

    /// <summary>What a hand-edited file may bring: nulls and entries without an id.</summary>
    internal static List<GameCollection> Clean(List<GameCollection?>? list)
    {
        var kept = (list ?? []).OfType<GameCollection>().Where(c => c.Id is { Length: > 0 }).DistinctBy(c => c.Id).ToList();
        foreach (var c in kept) { c.Name ??= ""; c.Games = (c.Games ?? []).Where(k => k is not null).ToList(); }
        return kept;
    }
}
