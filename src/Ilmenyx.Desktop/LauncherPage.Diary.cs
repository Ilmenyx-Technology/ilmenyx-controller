// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>The play diary (<see cref="PlayDiary"/>): this page writes each session it followed; the Diário tab (<see cref="DiaryPage"/>) and the game's page read them.</summary>
public sealed partial class LauncherPage
{
    private readonly Dictionary<string, long> playClock = []; // Stopwatch time of each entry of playSince: a clock changed while playing does not stretch the session
    internal string DiaryPath => PlayDiary.PathFor(settingsPath);

    private void AddToDiary(string key, DateTimeOffset since)
    {
        if (!playClock.Remove(key, out long clock)) return;
        try { PlayDiary.Append(DiaryPath, new(key, games.FirstOrDefault(g => g.Key == key)?.Name ?? key, since, Stopwatch.GetElapsedTime(clock).TotalSeconds)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the end of the game goes on: its total is already saved
    }

    private void RekeyDiary(string from, string to)
    {
        try { PlayDiary.Rekey(DiaryPath, from, to); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The library's game behind each key a session may hold: its own and those of the entries joined into it.</summary>
    internal Dictionary<string, LibGame> DiaryGames() => games.SelectMany(g => KeysOf(g).Select(k => (k, g))).DistinctBy(x => x.k).ToDictionary(x => x.k, x => x.g);
    internal Bitmap? DiaryArt(LibGame g) => ArtFor(g, hero: false);

    /// <summary>The last three sessions of the game, under its play time.</summary>
    private async Task ShowRecentSessionsAsync(LibGame g)
    {
        IReadOnlyList<PlaySession> last = [];
        var keys = KeysOf(g);
        try { last = await Task.Run(() => PlayDiary.Read(DiaryPath).Where(s => keys.Contains(s.Key)).TakeLast(3).Reverse().ToList()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (current?.Key != g.Key) return;
        ovSessions.Children.Clear(); ovSessions.IsVisible = last.Count > 0;
        if (last.Count == 0) return;
        ovSessions.Children.Add(UiKit.Label(L.T("ÚLTIMAS SESSÕES")));
        foreach (var s in last) ovSessions.Children.Add(new TextBlock { Text = PlayDiary.When(s.Start, DateTimeOffset.Now, TimeZoneInfo.Local) + " · " + PlayTimeText(s.Seconds), FontSize = 12.5, Foreground = Palette.Muted });
    }
}
