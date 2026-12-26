// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public class GameCollectionsTests
{
    private static LibGame Game(string id) => new("Manual", id, id, "/x");
    private static GameCollection Get(IlmenyxSettings s, string id) => GameCollections.All(s).Single(c => c.Id == id);

    [Fact]
    public void FixedCollectionsAlwaysExistAndCannotBeRenamedOrDeleted()
    {
        var s = new IlmenyxSettings();
        Assert.Equal(["favorites", "queue", "finished"], GameCollections.All(s).Select(c => c.Id)); Assert.Empty(s.Collections);
        GameCollections.Set(s, GameCollections.Favorites, ["a"], true);
        GameCollections.Rename(s, GameCollections.Favorites, "X"); GameCollections.Delete(s, GameCollections.Favorites);
        Assert.Equal(["a"], Get(s, GameCollections.Favorites).Games); Assert.Equal("", Get(s, GameCollections.Favorites).Name);
    }

    [Fact]
    public void FinishedAndQueuedExcludeEachOtherAndAGameMayBeInSeveral()
    {
        var s = new IlmenyxSettings();
        GameCollections.Set(s, GameCollections.Favorites, ["a"], true); GameCollections.Set(s, GameCollections.Queue, ["a"], true);
        GameCollections.Set(s, GameCollections.Finished, ["a"], true);
        Assert.False(GameCollections.Has(s, GameCollections.Queue, ["a"])); Assert.True(GameCollections.Has(s, GameCollections.Favorites, ["a"]));
        GameCollections.Set(s, GameCollections.Queue, ["a"], true); Assert.False(GameCollections.Has(s, GameCollections.Finished, ["a"]));
        GameCollections.Set(s, GameCollections.Queue, ["a"], false); Assert.False(GameCollections.Has(s, GameCollections.Finished, ["a"]));
    }

    [Fact]
    public void JoinedEntriesCountAsOneGame()
    {
        var s = new IlmenyxSettings();
        GameCollections.Set(s, GameCollections.Queue, ["Linux:x"], true);
        GameCollections.Set(s, GameCollections.Queue, ["Manual:x", "Linux:x"], true); // joined later under a hand-added entry
        Assert.Equal(["Linux:x"], Get(s, GameCollections.Queue).Games);
        GameCollections.Set(s, GameCollections.Finished, ["Manual:x", "Linux:x"], true); Assert.Empty(Get(s, GameCollections.Queue).Games);
        GameCollections.Set(s, GameCollections.Finished, ["Manual:x", "Linux:x"], false); Assert.Empty(Get(s, GameCollections.Finished).Games);
    }

    [Theory]
    [InlineData("  ", false)] [InlineData(null, false)] [InlineData("favoritos", false)] [InlineData(" rpg ", false)] [InlineData("RPG 2", true)]
    [InlineData("1234567890123456789012345678901234567890", true)] [InlineData("12345678901234567890123456789012345678901", false)]
    public void NamesAreTrimmedShortAndUnique(string? name, bool ok)
    {
        var s = new IlmenyxSettings(); Assert.Null(GameCollections.Create(s, " RPG ", ["a"])); var rpg = s.Collections[0];
        Assert.Equal("RPG", rpg.Name); Assert.Equal(["a"], rpg.Games);
        Assert.Equal(ok, GameCollections.Create(s, name) is null); Assert.Equal(ok ? 2 : 1, s.Collections.Count);
        Assert.Null(GameCollections.Rename(s, rpg.Id, "rpg")); Assert.Equal("rpg", rpg.Name); // its own name is not a repetition
    }

    [Fact]
    public void ACollectionFollowsAProgramThatMovedAndForgetsARemovedGame()
    {
        var s = new IlmenyxSettings { CustomGames = [new() { Name = "G", Exe = "/run/user/1000/doc/ab/g.exe" }] };
        GameCollections.Create(s, "X", ["Steam:1"]); s.Collections[0].Games.AddRange(["Manual:/run/user/1000/doc/ab/g.exe", "Steam:2"]);
        Assert.True(DocumentPortal.Migrate(s, _ => "/jogos/g.exe", _ => "G"));
        Assert.Equal(["Steam:1", "Manual:/jogos/g.exe", "Steam:2"], s.Collections[0].Games);
        GameCollections.Rekey(s, "Steam:1", "Steam:2"); Assert.Equal(["Manual:/jogos/g.exe", "Steam:2"], s.Collections[0].Games); // both were there: one stays
        GameCollections.Forget(s, "Manual:/jogos/g.exe"); Assert.Equal(["Steam:2"], s.Collections[0].Games);
    }

    [Fact]
    public void GamesComeInTheOrderTheyWerePutAndOnlyThoseShown()
    {
        var c = new GameCollection { Id = "c", Games = ["Manual:b", "Manual:gone", "Linux:a"] };
        Assert.Equal(["b", "a"], GameCollections.GamesIn(c, [Game("a"), Game("b"), Game("d")], g => [g.Key, "Linux:" + g.Id]).Select(g => g.Id));
    }

    [Fact]
    public void SettingsSurviveNullsAndKeepUnknownFields()
    {
        string dir = Directory.CreateTempSubdirectory("ilmenyx-col-").FullName, path = Path.Combine(dir, "settings.json");
        try
        {
            File.WriteAllText(path, """{"Collections": null}"""); Assert.Empty(IlmenyxSettings.Load(path).Collections);
            File.WriteAllText(path, """{"Collections": [null, {"Id": null}, {"Id": "x", "Name": null, "Games": null, "Cor": "azul"}, {"Id": "x"}, {"Id": "y", "Name": "Y", "Games": ["Steam:1", null]}]}""");
            var s = IlmenyxSettings.Update(path, _ => { });
            Assert.Equal(["x", "y"], s.Collections.Select(c => c.Id)); Assert.Equal(["Steam:1"], s.Collections[1].Games);
            Assert.Contains("azul", File.ReadAllText(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class GamePickerTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Local);
    private static PickFacts Facts(string id, bool queued = false, bool finished = false, bool open = false, int? days = null, double hours = 0) =>
        new(new("Steam", id, id, "/x"), queued, finished, open, days is { } d ? new DateTimeOffset(Now.AddDays(-d)) : null, hours * 3600);

    [Fact]
    public void GroupsLeaveOutFinishedAndOpenGames()
    {
        PickFacts[] all = [Facts("new"), Facts("queued", queued: true, days: 1, hours: 2), Facts("done", finished: true), Facts("open", open: true), Facts("old", days: 14, hours: 1), Facts("recent", days: 13, hours: 1), Facts("glimpse", days: 90, hours: 0.01)];
        string Ids(PickFrom f) => string.Join(",", GamePicker.Group(all, f, Now).Select(x => x.Game.Id));
        Assert.Equal("new,queued,old,recent,glimpse", Ids(PickFrom.Any)); Assert.Equal("queued", Ids(PickFrom.Queue));
        Assert.Equal("new", Ids(PickFrom.NeverPlayed)); Assert.Equal("old", Ids(PickFrom.Stopped));
    }

    [Fact]
    public void NoGameRepeatsBeforeTheGroupEndsNorTwiceInARow()
    {
        var group = Enumerable.Range(0, 5).Select(i => Facts("g" + i)).ToList(); var picker = new GamePicker(n => n - 1);
        var ids = Enumerable.Range(0, 10).Select(_ => picker.Next(group)!.Game.Id).ToList();
        Assert.Equal(5, ids.Take(5).Distinct().Count()); Assert.Equal(5, ids.Skip(5).Distinct().Count());
        Assert.All(ids.Zip(ids.Skip(1)), p => Assert.NotEqual(p.First, p.Second));
        Assert.Equal("g0", new GamePicker(_ => 0).Next(group)!.Game.Id); Assert.Null(picker.Next([]));
        var one = new GamePicker(); Assert.Equal(one.Next([group[0]]), one.Next([group[0]]));
    }

    [Theory]
    [InlineData(PickFrom.Any, true, 21, 12, "Está na sua fila.")]
    [InlineData(PickFrom.Stopped, true, 21, 12, "Você parou há 3 semanas, com 12 h de jogo pelo Ilmenyx.")]
    [InlineData(PickFrom.Any, false, 21, 0.5, "Você parou há 3 semanas, com 30 min de jogo pelo Ilmenyx.")]
    [InlineData(PickFrom.Any, false, 60, 12, "Você parou há 2 meses, com 12 h de jogo pelo Ilmenyx.")]
    [InlineData(PickFrom.Any, false, 800, 12, "Você parou há 2 anos, com 12 h de jogo pelo Ilmenyx.")]
    [InlineData(PickFrom.Any, false, 3, 12, "A última vez pelo Ilmenyx foi há 3 dias.")]
    [InlineData(PickFrom.Any, false, 0, 12, "Você jogou hoje pelo Ilmenyx.")]
    [InlineData(PickFrom.NeverPlayed, true, null, 0, "Você ainda não jogou pelo Ilmenyx.")]
    public void TheReasonIsTrueForTheGame(PickFrom from, bool queued, int? days, double hours, string text) => Assert.Equal(text, GamePicker.Reason(Facts("g", queued, days: days, hours: hours), from, Now));
}
