// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Desktop;
using Xunit;

namespace Ilmenyx.Tests;

public class SofaLogicTests
{
    private static LibGame Game(string id, string name = "G") => new("Steam", id, name, "/x");

    [Fact]
    public void ContinueRowKeepsOnlyPlayedGamesNewestFirst()
    {
        var a = Game("1"); var b = Game("2"); var c = Game("3"); var now = DateTimeOffset.UtcNow;
        DateTimeOffset? At(LibGame g) => g.Id == "1" ? now.AddDays(-3) : g.Id == "3" ? now : null;
        Assert.Equal([c, a], SofaLogic.Continue([a, b, c], At));
        Assert.Empty(SofaLogic.Continue([b], At));
    }

    [Theory]
    [InlineData(PadNav.Right, 0, 1)] [InlineData(PadNav.Right, 11, 11)] [InlineData(PadNav.Left, 8, 7)] [InlineData(PadNav.Left, 7, null)]
    [InlineData(PadNav.Down, 2, 9)] [InlineData(PadNav.Down, 6, 11)] [InlineData(PadNav.Down, 9, 9)] [InlineData(PadNav.Up, 9, 2)] [InlineData(PadNav.Up, 3, null)]
    public void MovesInAGridOfTwelveCoversAndSevenColumns(PadNav a, int from, int? to) => Assert.Equal(to, SofaLogic.Move(a, from, 12, 7));

    [Fact]
    public void ASingleRowHoldsAtItsEndsAndAnEmptyOneHasNoSelection()
    {
        Assert.Equal(0, SofaLogic.Move(PadNav.Left, 0, 5, 5));
        Assert.Equal(4, SofaLogic.Move(PadNav.Right, 4, 5, 5));
        Assert.Null(SofaLogic.Move(PadNav.Right, 0, 0, 5));
    }

    [Theory]
    [InlineData(0, 0, 2, 9, 0)] [InlineData(1, 0, 2, 9, 0)] [InlineData(2, 0, 2, 9, 1)] [InlineData(8, 1, 2, 9, 7)] [InlineData(3, 7, 2, 9, 3)] [InlineData(0, 5, 7, 3, 0)] [InlineData(4, 0, 0, 9, 4)]
    public void ScrollsAsLittleAsPossible(int line, int first, int fit, int lines, int expected) => Assert.Equal(expected, SofaLogic.Scroll(line, first, fit, lines));

    [Theory]
    [InlineData(1744, 7)] [InlineData(1552, 6)] [InlineData(2384, 10)] [InlineData(150, 1)]
    public void ShelfAlwaysFitsItsWidth(double width, int columns)
    {
        var (n, cover) = SofaLogic.Shelf(width);
        Assert.Equal(columns, n); Assert.True(cover > 0 && n * cover + (n - 1) * SofaLogic.ShelfGap <= width);
    }

    [Theory]
    [InlineData("Pokémon", "pokemon", true)] [InlineData("Half-Life 2", "HALF LIFE", true)] [InlineData("Celeste", "LEST", true)] [InlineData("Celeste", "x", false)] [InlineData("Celeste", " ", true)]
    public void SearchIgnoresAccentsCaseAndSymbols(string name, string query, bool found) => Assert.Equal(found, SofaLogic.Matches(name, query));

    [Fact]
    public void EveryKeyIsReachableAndTheKeyboardIsLeftOnlyByTheRight()
    {
        var seen = new HashSet<int> { 0 }; var todo = new Queue<int>([0]);
        while (todo.TryDequeue(out int k))
            foreach (var a in new[] { PadNav.Up, PadNav.Down, PadNav.Left, PadNav.Right })
                if (SofaLogic.MoveKey(a, k) is { } n) { Assert.InRange(n, 0, SofaLogic.KeyDone); if (seen.Add(n)) todo.Enqueue(n); }
                else Assert.Equal(PadNav.Right, a);
        Assert.Equal(SofaLogic.KeyDone + 1, seen.Count);
        Assert.Null(SofaLogic.MoveKey(PadNav.Right, 5)); Assert.Null(SofaLogic.MoveKey(PadNav.Right, SofaLogic.KeyDone));
    }

    [Theory]
    [InlineData(0, "Jogado hoje")] [InlineData(1, "Jogado ontem")] [InlineData(3, "Jogado há 3 dias")] [InlineData(20, "Jogado há 2 semanas")] [InlineData(120, "Jogado há 4 meses")] [InlineData(800, "Jogado há 2 anos")]
    public void LastPlayedReadsAsARelativeDate(int days, string text)
    {
        var now = new DateTime(2026, 12, 26, 0, 30, 0, DateTimeKind.Local);
        Assert.Equal(text, SofaLogic.PlayedAgo(new DateTimeOffset(now.AddDays(-days)), now));
        Assert.Null(SofaLogic.PlayedAgo(null, now));
    }

    [Fact]
    public void PlayTimeIsOnlyShownFromAMinuteOn()
    {
        Assert.Null(SofaLogic.Played(59)); Assert.Equal("45 min de jogo", SofaLogic.Played(45 * 60)); Assert.Equal("37 h de jogo", SofaLogic.Played(37.9 * 3600));
    }

    [Theory]
    [InlineData(false, false, true, false, false, true)] [InlineData(false, false, false, true, false, true)] [InlineData(false, true, false, false, false, false)] // no game: the active window or an open question
    [InlineData(true, false, true, false, false, false)] [InlineData(true, false, false, true, true, false)] // a game open: the pad is the game's
    [InlineData(true, true, true, false, false, true)] [InlineData(true, true, false, true, true, true)] [InlineData(true, true, false, true, false, false)] // couch mode: only while really in front
    public void PadNavigatesOnlyWhenTheWindowOwnsIt(bool game, bool sofa, bool active, bool question, bool questionActive, bool expected) =>
        Assert.Equal(expected, GamesPadNavigation.Allowed(game, sofa, active, question, questionActive));

    [Fact]
    public void TopButtonIsNamedLikeTheOthers() { Assert.Equal("△", PadRouter.TopGlyph(GamepadFamily.PlayStation)); Assert.Equal("Ⓨ", PadRouter.TopGlyph(GamepadFamily.Xbox)); }

    [Fact]
    public void SteamArtIsFoundInTheOldAndInTheHashedFolders()
    {
        string root = Directory.CreateTempSubdirectory("ilx-sofa-").FullName;
        try
        {
            string cache = Path.Combine(root, "appcache", "librarycache");
            void Put(params string[] parts) { string f = Path.Combine([cache, .. parts]); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, "x"); }
            Put("10", "logo.png"); Put("20", "0abc", "logo.png"); Put("20", "0abc", "library_capsule.jpg"); Put("30_logo.png");
            foreach (var id in new[] { "10", "20", "30" }) Assert.NotNull(GameArt.SteamFile(root, id, "logo.png"));
            Assert.EndsWith("library_capsule.jpg", GameArt.SteamFile(root, "20", "library_600x900.jpg", "library_capsule.jpg"));
            Assert.Null(GameArt.SteamFile(root, "40", "logo.png")); Assert.Null(GameArt.SteamFile(root, "../10", "logo.png")); Assert.Null(GameArt.SteamFile(null, "10", "logo.png"));
        }
        finally { Directory.Delete(root, true); }
    }
}
