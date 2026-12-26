// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class PlayDiaryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ilmenyx-diary-").FullName;
    private string File_ => Path.Combine(folder, "play-diary.jsonl");
    public void Dispose() => Directory.Delete(folder, true);

    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.CreateCustomTimeZone("t-3", TimeSpan.FromHours(-3), "t-3", "t-3");
    /// <summary>Summer time that begins at midnight of October 18th (23:59 → 01:00) and ends at midnight of February 21st (→ 23:00), as Brazil had.</summary>
    private static readonly TimeZoneInfo Summer = TimeZoneInfo.CreateCustomTimeZone("t-3s", TimeSpan.FromHours(-3), "t-3s", "t-3s", "t-3d",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2000, 1, 1), new(2100, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1), 10, 18), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1), 2, 21))]);
    private static PlaySession At(string local, double hours, string key = "Manual:a", string name = "A", int offset = -3) =>
        new(key, name, new DateTimeOffset(DateTime.Parse(local, CultureInfo.InvariantCulture), TimeSpan.FromHours(offset)), hours * 3600);

    [Fact]
    public void KeepsTheOrderAndSkipsWhatItDoesNotUnderstand()
    {
        Assert.Empty(PlayDiary.Read(File_));
        PlayDiary.Append(File_, At("2026-12-26 21:10", 1.5, "Manual:C:\\Jogos\\Ação.exe", "Ação \"2\""));
        File.AppendAllText(File_, "lixo\n\n[1]\n{\"v\":1,\"key\":\"x\"}\n{\"v\":2,\"key\":\"x\",\"name\":\"x\",\"start\":\"2026-12-26T00:00:00Z\",\"seconds\":600}\n{\"v\":1,\"key\":\"x\",\"name\":\"x\",\"start\":\"2026-12-26T00:00:00Z\",\"seconds\":1e300}\n{\"v\":1,\"key\":\"cort");
        PlayDiary.Append(File_, At("2026-12-27 10:00", 1, "Steam:1", "B")); // after a line cut short
        var read = PlayDiary.Read(File_);
        Assert.Equal(["Ação \"2\"", "B"], read.Select(s => s.Name)); Assert.Equal("Manual:C:\\Jogos\\Ação.exe", read[0].Key);
        Assert.Equal(TimeSpan.Zero, read[0].Start.Offset); Assert.Equal(At("2026-12-26 21:10", 1).Start, read[0].Start); Assert.Equal(5400, read[0].Seconds);
    }

    [Theory]
    [InlineData(59.9, false)] [InlineData(60, true)] [InlineData(-5, false)] [InlineData(double.NaN, false)] [InlineData(double.PositiveInfinity, false)]
    public void ShortOrImpossibleSessionsStayOut(double seconds, bool kept)
    {
        PlayDiary.Append(File_, new("Steam:1", "A", DateTimeOffset.UtcNow, seconds)); Assert.Equal(kept, PlayDiary.Read(File_).Count == 1);
    }

    [Fact]
    public void RekeyMovesOnlyThatGameAndKeepsUnknownLines()
    {
        PlayDiary.Append(File_, At("2026-12-01 10:00", 1, "Manual:/old/ç.exe")); PlayDiary.Append(File_, At("2026-12-02 10:00", 1, "Steam:1"));
        byte[] odd = [.. "{\"v\":9,\"key\":\"Manual:/old/ç.exe\"}\n"u8, 0xFF, 0xC3, (byte)'\n']; // a newer version's line and broken bytes
        using (var f = new FileStream(File_, FileMode.Append)) f.Write(odd);
        File.AppendAllText(File_, "{\"v\":1,\"key\":\"Manual:/old/\\u00e7.exe\",\"name\":\"A\",\"start\":\"2026-12-03T00:00:00Z\",\"seconds\":600,\"novo\":7}\n");
        PlayDiary.Rekey(File_, "Manual:/old/ç.exe", "Manual:/new/é.exe");
        Assert.Equal(["Manual:/new/é.exe", "Steam:1", "Manual:/new/é.exe"], PlayDiary.Read(File_).Select(s => s.Key));
        var bytes = File.ReadAllBytes(File_); Assert.True(bytes.AsSpan().IndexOf(odd) > 0); Assert.Contains("\"novo\":7", File.ReadAllText(File_));
        var before = File.GetLastWriteTimeUtc(File_); PlayDiary.Rekey(File_, "Steam:404", "Steam:1"); Assert.Equal(before, File.GetLastWriteTimeUtc(File_));
        PlayDiary.Delete(File_); Assert.False(File.Exists(File_)); PlayDiary.Rekey(File_, "a", "b"); Assert.False(File.Exists(File_));
    }

    [Fact]
    public void AMovedPortalGameTellsItsOldAndNewKeys()
    {
        var s = new IlmenyxSettings(); s.CustomGames.Add(new() { Name = "A", Exe = "/run/user/1000/doc/ab12/a.exe" }); var moved = new List<(string, string)>();
        Assert.True(DocumentPortal.Migrate(s, _ => "/home/x/a.exe", _ => "A", (from, to) => moved.Add((from, to))));
        Assert.Equal([("Manual:/run/user/1000/doc/ab12/a.exe", "Manual:/home/x/a.exe")], moved);
    }

    [Fact]
    public void ASessionIsSplitAtLocalMidnight()
    {
        Assert.Equal([(new DateOnly(2026, 12, 31), 3600.0), (new DateOnly(2027, 1, 1), 7200.0)], PlayDiary.Days(At("2026-12-31 23:00", 3), Brasilia));
        Assert.Equal(3, PlayDiary.Days(At("2026-12-01 12:00", 48), Brasilia).Count());
    }

    [Fact]
    public void SummerTimeKeepsEverySecondOnTheRightDay()
    {
        // 22:00 to 02:00 on the clock is 3 h: the day begins at 01:00.
        Assert.Equal([(new DateOnly(2026, 10, 17), 7200.0), (new DateOnly(2026, 10, 18), 3600.0)], PlayDiary.Days(At("2026-10-17 22:00", 3), Summer));
        // February 20th has 25 hours.
        var days = PlayDiary.Days(At("2027-02-20 22:00", 4, offset: -2), Summer).ToList();
        Assert.Equal(4 * 3600, days.Sum(d => d.Seconds)); Assert.Equal(3 * 3600, days.Where(d => d.Day == new DateOnly(2027, 2, 20)).Sum(d => d.Seconds));
    }

    [Theory]
    [InlineData(DayOfWeek.Sunday, "2026-12-27", 3600, 7200)] [InlineData(DayOfWeek.Monday, "2026-12-21", 10800, 0)]
    public void WeeksBeginOnTheDayOfTheCulture(DayOfWeek first, string start, double now, double before)
    {
        // Saturday 22:00 to Sunday 01:00.
        var weeks = PlayDiary.Weeks([At("2026-12-26 22:00", 3)], At("2026-12-27 12:00", 0).Start, first, Brasilia);
        Assert.Equal(12, weeks.Count); Assert.Equal(DateOnly.Parse(start, CultureInfo.InvariantCulture), weeks[^1].Start); Assert.Equal((now, before), (weeks[^1].Seconds, weeks[^2].Seconds));
        Assert.True(weeks[0].Before); Assert.False(weeks[^1].Before); Assert.Equal(first == DayOfWeek.Monday, weeks[^2].Before);
    }

    [Fact]
    public void TheComparisonNeverCallsAnUnfinishedWeekALoss()
    {
        string T(double s) => $"{s / 3600} h";
        Assert.Null(PlayDiary.Comparison(3600, 0, T)); Assert.Equal("2 h a mais que na semana passada", PlayDiary.Comparison(3 * 3600, 3600, T));
        Assert.Equal("Semana passada: 5 h", PlayDiary.Comparison(3600, 5 * 3600, T)); Assert.Equal("Semana passada: 1 h", PlayDiary.Comparison(3600, 3600, T));
    }

    [Fact]
    public void TheYearCountsJoinedEntriesOnceAndSaysWhenTheDiaryBegan()
    {
        PlaySession[] all = [At("2026-11-10 10:00", 2, "Linux:x"), At("2026-11-10 20:00", 3, "Manual:x"), At("2026-12-05 10:00", 4, "Steam:1", "B"), At("2026-12-31 23:00", 5, "Steam:2", "C")];
        string Id(string k) => k == "Linux:x" ? "Manual:x" : k;
        var y = PlayDiary.Year(all, 2026, Id, Brasilia);
        Assert.Equal((10 * 3600.0, 3, 3), (y.Seconds, y.Games, y.Days)); Assert.Equal(["Manual:x", "Steam:1", "Steam:2"], y.Top.Select(g => g.Id));
        Assert.Equal((11, 5 * 3600.0), (y.BestMonth, y.BestMonthSeconds)); Assert.Equal("C", y.Longest!.Name); Assert.Equal(new DateOnly(2026, 11, 10), y.Since);
        var next = PlayDiary.Year(all, 2027, Id, Brasilia);
        Assert.Equal((4 * 3600.0, 1, 1), (next.Seconds, next.Games, next.Days)); Assert.Null(next.Longest); Assert.Null(next.Since);
        Assert.Equal([2027, 2026], PlayDiary.Years(all, Brasilia));
    }

    [Fact]
    public void WhenIsTodayYesterdayOrTheDate()
    {
        var now = At("2026-12-26 00:30", 0).Start; var hour = new DateTime(2026, 1, 1, 21, 10, 0).ToString("t", CultureInfo.CurrentCulture);
        Assert.Equal("hoje às " + new DateTime(2026, 1, 1, 0, 5, 0).ToString("t", CultureInfo.CurrentCulture), PlayDiary.When(At("2026-12-26 00:05", 0).Start, now, Brasilia));
        Assert.Equal("ontem às " + hour, PlayDiary.When(At("2026-12-25 21:10", 0).Start, now, Brasilia));
        Assert.Equal(new DateTime(2026, 12, 24).ToString("d", CultureInfo.CurrentCulture), PlayDiary.When(At("2026-12-24 21:10", 0).Start, now, Brasilia));
    }
}
