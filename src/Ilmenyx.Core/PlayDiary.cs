// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ilmenyx.Core;

/// <summary>One time a game was open and followed by Ilmenyx. <see cref="Name"/> is the name it had then, so a game that left the library keeps it.</summary>
public sealed record PlaySession(string Key, string Name, DateTimeOffset Start, double Seconds);

/// <summary>Seconds played in the week that starts at <see cref="Start"/>. <see cref="Before"/>: it ended before the first session, so nothing is known about it.</summary>
public sealed record DiaryWeek(DateOnly Start, double Seconds, bool Before);

public sealed record DiaryGame(string Id, double Seconds);

/// <param name="Top">Most played first, at most five.</param>
/// <param name="Since">The day the diary began, when that was after January 1st of this year; null when it covers the year from its start.</param>
public sealed record DiaryYear(int Year, double Seconds, int Games, int Days, IReadOnlyList<DiaryGame> Top, int BestMonth, double BestMonthSeconds, PlaySession? Longest, DateOnly? Since);

/// <summary>
/// The play diary: play-diary.jsonl next to the settings, one JSON line per session, oldest first. Lines this version does not understand (damaged, or from a newer one) are skipped
/// when reading and kept as they are when the file is rewritten. The calendar rules split a session at local midnight; the file always holds it whole, in UTC.
/// </summary>
public static class PlayDiary
{
    private const int Version = 1;
    private const double MinSeconds = 60, MaxSeconds = 366 * 86400.0;

    public static string PathFor(string settingsPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "play-diary.jsonl");

    private static bool Valid(PlaySession s) => s.Key.Length > 0 && s.Seconds is >= MinSeconds and <= MaxSeconds && s.Start.Year is > 1970 and < 9000; // NaN fails too

    /// <summary>Adds a session; one under a minute (or with an impossible duration) is not kept.</summary>
    public static void Append(string path, PlaySession s)
    {
        if (!Valid(s)) return;
        string line = JsonSerializer.Serialize(new { v = Version, key = s.Key, name = s.Name, start = s.Start.UtcDateTime, seconds = Math.Round(s.Seconds) }) + "\n"; // ASCII only: the serializer escapes the rest
        using var _ = Lock(path);
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        if (file.Length > 0) { file.Seek(-1, SeekOrigin.End); if (file.ReadByte() != '\n') line = "\n" + line; } // the last write was cut short: do not join its line
        file.Write(Encoding.ASCII.GetBytes(line));
    }

    /// <summary>The sessions in the order they were recorded. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file exists and cannot be read.</summary>
    public static IReadOnlyList<PlaySession> Read(string path)
    {
        if (!File.Exists(path)) return [];
        using var _ = Lock(path);
        return File.ReadLines(path).Select(Parse).OfType<PlaySession>().ToList();
    }

    private static PlaySession? Parse(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject o || (int?)o["v"] is not Version) return null;
            var s = new PlaySession((string?)o["key"] ?? "", (string?)o["name"] ?? "", new DateTimeOffset(DateTime.SpecifyKind((DateTime)o["start"]!, DateTimeKind.Utc)), (double)o["seconds"]!);
            return Valid(s) ? s : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException) { return null; }
    }

    /// <summary>The key of a hand-added game changed (<see cref="GameCollections.Rekey"/>): its sessions follow it. Every other line stays byte by byte.</summary>
    public static void Rekey(string path, string from, string to)
    {
        if (!File.Exists(path)) return;
        using var _ = Lock(path);
        bool changed = false;
        var lines = File.ReadAllLines(path, Encoding.Latin1).Select(line => // Latin1 keeps bytes that are not valid text
        {
            if (Parse(line)?.Key != from) return line;
            var o = JsonNode.Parse(line)!; o["key"] = to; changed = true; return o.ToJsonString();
        }).ToList();
        if (!changed) return;
        string temp = path + ".tmp";
        File.Copy(path, temp, overwrite: true); // keeps the file's permissions
        File.WriteAllText(temp, string.Concat(lines.Select(l => l + "\n")), Encoding.Latin1);
        File.Move(temp, path, overwrite: true);
    }

    public static void Delete(string path) { using var _ = Lock(path); File.Delete(path); }

    private static FileStream? Lock(string path) => IlmenyxSettings.AcquireFileLock(path + ".lock", IlmenyxSettings.LockTimeout);

    // ---------------------------------------------------------------- calendar

    private static DateOnly DateOf(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    /// <summary>The instant a local day begins. Some zones change to summer time at midnight: that day begins at 01:00.</summary>
    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var t = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(t)) t = t.AddMinutes(15);
        return new(t, zone.IsAmbiguousTime(t) ? zone.GetAmbiguousTimeOffsets(t).Max() : zone.GetUtcOffset(t));
    }

    /// <summary>The seconds of a session in each local day it touched.</summary>
    public static IEnumerable<(DateOnly Day, double Seconds)> Days(PlaySession s, TimeZoneInfo zone)
    {
        var end = s.Start.AddSeconds(s.Seconds);
        for (var at = s.Start; at < end;)
        {
            var day = DateOf(at, zone); var next = StartOf(day.AddDays(1), zone);
            if (next <= at) next = at.AddHours(1); // the clock went back across midnight
            if (next > end) next = end;
            yield return (day, (next - at).TotalSeconds); at = next;
        }
    }

    public static DateOnly WeekOf(DateOnly day, DayOfWeek first) => day.AddDays(-(((int)day.DayOfWeek - (int)first + 7) % 7));

    /// <summary>The last <paramref name="count"/> weeks, the current one last.</summary>
    public static IReadOnlyList<DiaryWeek> Weeks(IReadOnlyList<PlaySession> sessions, DateTimeOffset now, DayOfWeek first, TimeZoneInfo zone, int count = 12)
    {
        var current = WeekOf(DateOf(now, zone), first);
        var sums = sessions.SelectMany(s => Days(s, zone)).GroupBy(d => WeekOf(d.Day, first)).ToDictionary(g => g.Key, g => g.Sum(d => d.Seconds));
        var began = sums.Count == 0 ? current : sums.Keys.Min();
        return Enumerable.Range(0, count).Select(i => current.AddDays(7 * (i - count + 1))).Select(w => new DiaryWeek(w, sums.GetValueOrDefault(w), w < began)).ToList();
    }

    /// <summary>This week against the last one. The week in course is not over, so having played less only shows what the last one was; null when nothing was played then.</summary>
    /// <param name="time">Writes a duration.</param>
    public static string? Comparison(double week, double last, Func<double, string> time) =>
        last < MinSeconds ? null : week - last >= MinSeconds ? L.T($"{time(week - last)} a mais que na semana passada") : L.T($"Semana passada: {time(last)}");

    public static IReadOnlyList<int> Years(IReadOnlyList<PlaySession> sessions, TimeZoneInfo zone) => sessions.SelectMany(s => Days(s, zone)).Select(d => d.Day.Year).Distinct().OrderDescending().ToList();

    /// <param name="idOf">Which game a session's key belongs to: entries joined in the library are one game.</param>
    public static DiaryYear Year(IReadOnlyList<PlaySession> sessions, int year, Func<string, string> idOf, TimeZoneInfo zone)
    {
        var parts = sessions.SelectMany(s => Days(s, zone).Select(d => (Id: idOf(s.Key), d.Day, d.Seconds))).Where(p => p.Day.Year == year).ToList();
        var games = parts.GroupBy(p => p.Id).Select(g => new DiaryGame(g.Key, g.Sum(p => p.Seconds))).OrderByDescending(g => g.Seconds).ToList();
        var month = parts.GroupBy(p => p.Day.Month).Select(g => (Month: g.Key, Seconds: g.Sum(p => p.Seconds))).OrderByDescending(m => m.Seconds).FirstOrDefault();
        DateOnly? began = sessions.Count == 0 ? null : DateOf(sessions.Min(s => s.Start), zone);
        return new(year, parts.Sum(p => p.Seconds), games.Count, parts.Select(p => p.Day).Distinct().Count(), games.Take(5).ToList(), month.Month, month.Seconds,
            sessions.Where(s => DateOf(s.Start, zone).Year == year).MaxBy(s => s.Seconds), began is { } b && b.Year == year && b.DayOfYear > 1 ? b : null);
    }

    /// <summary>"hoje às 21:10", "ontem às 21:10", else the date.</summary>
    public static string When(DateTimeOffset start, DateTimeOffset now, TimeZoneInfo zone)
    {
        var t = TimeZoneInfo.ConvertTime(start, zone).DateTime;
        string hour = t.ToString("t", CultureInfo.CurrentCulture);
        return (DateOf(now, zone).DayNumber - DateOnly.FromDateTime(t).DayNumber) switch { 0 => L.T($"hoje às {hour}"), 1 => L.T($"ontem às {hour}"), _ => t.ToString("d", CultureInfo.CurrentCulture) };
    }
}
