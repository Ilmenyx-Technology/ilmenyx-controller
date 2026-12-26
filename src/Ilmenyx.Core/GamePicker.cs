// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>What "O que jogar hoje?" draws from.</summary>
public enum PickFrom { Any, Queue, NeverPlayed, Stopped }

/// <summary>What is known here about a game: play time and last time count only what Ilmenyx opened, so no text may claim more than that.</summary>
public sealed record PickFacts(LibGame Game, bool Queued, bool Finished, bool Open, DateTimeOffset? LastPlayed, double Seconds);

/// <summary>"O que jogar hoje?": who is in the draw, the true reason to show and the draw itself.</summary>
/// <param name="roll">Index from 0 to n-1 (n given); replaceable for tests.</param>
public sealed class GamePicker(Func<int, int>? roll = null)
{
    public const int StoppedDays = 14;
    private readonly Func<int, int> roll = roll ?? Random.Shared.Next;
    private readonly HashSet<string> seen = [];
    private string? last;

    /// <summary>A game never comes back before every other one of the same group was drawn.</summary>
    public PickFacts? Next(IReadOnlyList<PickFacts> group)
    {
        if (group.Count == 0) return null;
        var fresh = group.Where(f => !seen.Contains(f.Game.Key)).ToList();
        if (fresh.Count == 0)
        {
            foreach (var f in group) seen.Remove(f.Game.Key);
            fresh = group.Count == 1 ? [.. group] : group.Where(f => f.Game.Key != last).ToList();
        }
        var picked = fresh[roll(fresh.Count)];
        seen.Add(last = picked.Game.Key);
        return picked;
    }

    public static IReadOnlyList<PickFacts> Group(IEnumerable<PickFacts> all, PickFrom from, DateTime now) => all.Where(f => !f.Finished && !f.Open && from switch
    {
        PickFrom.Queue => f.Queued,
        PickFrom.NeverPlayed => Never(f),
        PickFrom.Stopped => Stopped(f, now),
        _ => true,
    }).ToList();

    private static bool Never(PickFacts f) => f.LastPlayed is null && f.Seconds <= 0;
    private static bool Stopped(PickFacts f, DateTime now) => f.Seconds >= 60 && f.LastPlayed is { } at && SofaLogic.DaysAgo(at, now) >= StoppedDays;

    /// <summary>One short sentence saying why this game: the group chosen, else the first thing that is true of it.</summary>
    public static string Reason(PickFacts f, PickFrom from, DateTime now)
    {
        if (f.Queued && from is PickFrom.Queue or PickFrom.Any) return L.T("Está na sua fila.");
        if (Never(f)) return L.T("Você ainda não jogou pelo Ilmenyx.");
        if (f.LastPlayed is not { } at) return "";
        int days = SofaLogic.DaysAgo(at, now), minutes = (int)(f.Seconds / 60);
        if (!Stopped(f, now)) return days switch { 0 => L.T("Você jogou hoje pelo Ilmenyx."), 1 => L.T("Você jogou ontem pelo Ilmenyx."), _ => L.T($"A última vez pelo Ilmenyx foi há {days} dias.") };
        string time = minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h";
        return days switch
        {
            < 60 => L.T($"Você parou há {days / 7} semanas, com {time} de jogo pelo Ilmenyx."),
            < 730 => L.T($"Você parou há {days / 30} meses, com {time} de jogo pelo Ilmenyx."),
            _ => L.T($"Você parou há {days / 365} anos, com {time} de jogo pelo Ilmenyx."),
        };
    }

    /// <summary>"Parou há 3 semanas, com 12 h", for a game of the <see cref="PickFrom.Stopped"/> group (always two weeks or more).</summary>
    public static string StoppedFor(PickFacts f, DateTime now)
    {
        int days = SofaLogic.DaysAgo(f.LastPlayed!.Value, now), minutes = (int)(f.Seconds / 60);
        string time = minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h";
        return days switch { < 60 => L.T($"Parou há {days / 7} semanas, com {time}"), < 730 => L.T($"Parou há {days / 30} meses, com {time}"), _ => L.T($"Parou há {days / 365} anos, com {time}") };
    }
}
