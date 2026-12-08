// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Pure rule, a fixture JSON and a fake HTTP handler; no network.
using System.Net;
using Ilmenyx.Core;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class ControllerCoverTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "ilmenyx-ctrl-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

    private static readonly Dictionary<string, string> Kbm = new() { ["south"] = "Space" };
    private const StoreControllerSupport U = StoreControllerSupport.Unknown, Full = StoreControllerSupport.Full, Partial = StoreControllerSupport.Partial;

    [Theory]
    [InlineData(false, false, U, false, false, CoverControllerReason.None)]            // nothing configured
    [InlineData(true, false, Full, false, false, CoverControllerReason.Accepts)]       // store says full
    [InlineData(true, false, Partial, false, false, CoverControllerReason.Accepts)]    // store says partial
    [InlineData(true, true, U, false, false, CoverControllerReason.Accepts)]           // user override on a Steam game
    [InlineData(false, true, U, false, false, CoverControllerReason.Accepts)]          // non-Steam switch
    [InlineData(false, false, U, true, false, CoverControllerReason.Emulation)]        // emulation
    [InlineData(true, false, U, true, false, CoverControllerReason.None)]              // Steam Input rules: emulation does not count
    [InlineData(false, false, U, false, true, CoverControllerReason.KeyboardMouse)]    // pad as keyboard/mouse
    [InlineData(false, false, U, true, true, CoverControllerReason.Emulation)]         // first match wins
    [InlineData(false, true, U, true, true, CoverControllerReason.Accepts)]
    public void ReasonTruthTable(bool steam, bool accepts, StoreControllerSupport store, bool emulate, bool kbm, CoverControllerReason expected)
    {
        var p = new GameProfile { AcceptsController = accepts, EmulateAs = emulate ? "xbox360" : null, KeyboardMouseOn = kbm, KeyboardMouseMap = kbm ? Kbm : null };
        Assert.Equal(expected, ControllerCover.Reason(p, steam, store));
        Assert.Equal(expected != CoverControllerReason.None, ControllerCover.Qualifies(p, steam, store));
    }

    [Fact]
    public void NullProfileAndUnknownStoreMeanNotAccepted() => Assert.Equal(CoverControllerReason.None, ControllerCover.Reason(null, true, U));

    [Fact]
    public void BadgeNeedsAConnectedPadAndSaysWhy()
    {
        var accepts = new GameProfile { AcceptsController = true };
        Assert.Null(ControllerCover.BadgeText(accepts, false, U, padConnected: false)); // no pad: hidden, no matter the reason
        Assert.Equal("Controle conectado · o jogo aceita controle\nVocê marcou", ControllerCover.BadgeText(accepts, false, U, true));
        Assert.Equal("Controle conectado · emulação como Xbox 360", ControllerCover.BadgeText(new GameProfile { EmulateAs = "xbox360" }, false, U, true));
        Assert.Equal("Controle conectado · teclado e mouse pelo controle", ControllerCover.BadgeText(new GameProfile { KeyboardMouseOn = true, KeyboardMouseMap = Kbm }, false, U, true));
        Assert.Null(ControllerCover.BadgeText(new GameProfile(), false, U, true));
        Assert.Equal("Controle conectado · o jogo aceita controle", ControllerCover.BadgeText(null, true, Full, true));
    }

    [Theory]
    [InlineData("{\"1245620\":{\"success\":true,\"data\":{\"controller_support\":\"full\"}}}", StoreControllerSupport.Full)]
    [InlineData("{\"1245620\":{\"success\":true,\"data\":{\"controller_support\":\"Partial\"}}}", StoreControllerSupport.Partial)]
    [InlineData("{\"1245620\":{\"success\":true,\"data\":[]}}", StoreControllerSupport.Unknown)]   // field absent: Steam returns an empty array
    [InlineData("{\"1245620\":{\"success\":true,\"data\":{\"controller_support\":\"none\"}}}", StoreControllerSupport.Unknown)]
    [InlineData("{\"1245620\":{\"success\":false}}", StoreControllerSupport.Unknown)]
    [InlineData("{\"999\":{\"success\":true,\"data\":{\"controller_support\":\"full\"}}}", StoreControllerSupport.Unknown)]
    [InlineData("not json", StoreControllerSupport.Unknown)]
    public void StoreAnswerParsing(string json, StoreControllerSupport expected) => Assert.Equal(expected, ControllerCover.ParseStore(json, "1245620"));

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Urls.Add(r.RequestUri!.ToString()); return Task.FromResult(respond(r)); }
    }

    private const string SteamFull = "{\"1245620\":{\"success\":true,\"data\":{\"controller_support\":\"full\"}}}";

    [Fact]
    public async Task SteamAnswerIsCachedWithDateAndSendsOnlyTheAppId()
    {
        var h = new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent(SteamFull) });
        var now = DateTime.UtcNow;
        var (s, cached) = await new CompatOnline(dir, h, () => now).ControllerSupportAsync("1245620");
        Assert.Equal(StoreControllerSupport.Full, s); Assert.False(cached);
        Assert.Equal("https://store.steampowered.com/api/appdetails?appids=1245620&filters=controller_support", h.Urls.Single());
        var (s2, cached2) = await new CompatOnline(dir, h, () => now.AddDays(29)).ControllerSupportAsync("1245620");
        Assert.Equal(StoreControllerSupport.Full, s2); Assert.True(cached2); Assert.Single(h.Urls);
        await new CompatOnline(dir, h, () => now.AddDays(31)).ControllerSupportAsync("1245620"); Assert.Equal(2, h.Urls.Count); // known answers last 30 days
        var file = File.ReadAllText(Path.Combine(dir, "online", "controller-support.json"));
        Assert.Contains("\"steam:1245620\"", file); Assert.Contains("\"Source\":\"Steam\"", file); Assert.Contains("\"At\"", file);
        await Assert.ThrowsAsync<ArgumentException>(() => new CompatOnline(dir, h).ControllerSupportAsync("1/../x"));
    }

    [Fact]
    public async Task UnknownAnswerIsCachedForAWeekOnly()
    {
        var h = new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent("{\"10\":{\"success\":true,\"data\":[]}}") });
        var now = DateTime.UtcNow;
        Assert.Equal(StoreControllerSupport.Unknown, (await new CompatOnline(dir, h, () => now).ControllerSupportAsync("10")).Support);
        await new CompatOnline(dir, h, () => now.AddDays(6)).ControllerSupportAsync("10"); Assert.Single(h.Urls);
        await new CompatOnline(dir, h, () => now.AddDays(8)).ControllerSupportAsync("10"); Assert.Equal(2, h.Urls.Count);
    }

    [Fact]
    public async Task OfflineIsNotCachedAsAnAnswer()
    {
        var h = new Fake(_ => new(HttpStatusCode.TooManyRequests));
        var online = new CompatOnline(dir, h);
        await Assert.ThrowsAsync<HttpRequestException>(() => online.ControllerSupportAsync("10"));
        await Assert.ThrowsAsync<HttpRequestException>(() => online.GogControllerSupportAsync("Hollow Knight"));
        Assert.False(File.Exists(Path.Combine(dir, "online", "controller-support.json")));
    }

    private static string GogFixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gog-catalog-hollow-knight.json"));

    [Theory]
    [InlineData("Hollow Knight", StoreControllerSupport.Full)]
    [InlineData("hollow knight", StoreControllerSupport.Full)]
    [InlineData("Hollow Knight: Silksong", StoreControllerSupport.Full)]
    [InlineData("Hollow Knight Silksong", StoreControllerSupport.Full)]  // punctuation does not matter
    [InlineData("Hollow", StoreControllerSupport.Unknown)]               // only an exact title counts
    [InlineData("Another Game", StoreControllerSupport.Unknown)]
    public void GogAnswerNeedsTheExactTitleAndTheFeature(string name, StoreControllerSupport expected) => Assert.Equal(expected, ControllerCover.ParseGog(GogFixture, name));

    [Theory]
    [InlineData("{\"products\":[{\"title\":\"Game\",\"features\":[{\"slug\":\"single\"}]}]}")]   // title matches, no controller feature
    [InlineData("{\"products\":[{\"title\":\"Game\"}]}")]
    [InlineData("{\"products\":[]}")]
    [InlineData("{\"products\":7}")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void GogAbsenceOrBadAnswerIsUnknown(string json) => Assert.Equal(StoreControllerSupport.Unknown, ControllerCover.ParseGog(json, "Game"));

    [Fact]
    public async Task GogLookupSendsOnlyTheNameAndIsCached()
    {
        var h = new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent(GogFixture) });
        var now = DateTime.UtcNow;
        var (s, cached) = await new CompatOnline(dir, h, () => now).GogControllerSupportAsync("Hollow Knight");
        Assert.Equal(StoreControllerSupport.Full, s); Assert.False(cached);
        Assert.Equal("https://catalog.gog.com/v1/catalog?query=like:Hollow%20Knight&limit=5&productType=in:game&locale=en-US", new Uri(h.Urls.Single()).AbsoluteUri);
        Assert.Contains("catalog.gog.com", CompatOnline.Hosts);
        var (_, cached2) = await new CompatOnline(dir, h, () => now.AddDays(1)).GogControllerSupportAsync("hollow  KNIGHT"); // same folded title
        Assert.True(cached2); Assert.Single(h.Urls);
        Assert.True((await new CompatOnline(dir, h).GogControllerSupportAsync("")).FromCache); // nothing to ask
        Assert.Single(h.Urls);
    }

    private static Func<string, CancellationToken, Task<(StoreControllerSupport, bool)>> Src(List<string> log, string tag, Func<string, StoreControllerSupport> answer, bool cached = false) =>
        (arg, _) => { log.Add(tag + ":" + arg); return Task.FromResult((answer(arg), cached)); };
    private static Func<string, CancellationToken, Task<(StoreControllerSupport, bool)>> Fail(List<string> log, string tag) =>
        (arg, _) => { log.Add(tag + ":" + arg); throw new HttpRequestException("403"); };

    [Fact]
    public async Task SteamWinsAndGogIsOnlyTheFallback()
    {
        var log = new List<string>();
        var f = new ControllerSupportFinder(Src(log, "steam", a => a == "1" ? Partial : U), Src(log, "gog", _ => Full));
        var (a, _) = await f.FindAsync("1", "A", default); Assert.Equal(new ControllerInfo(Partial, ControllerSource.Steam), a); Assert.Equal(["steam:1"], log); log.Clear();
        var (b, _) = await f.FindAsync("2", "B", default); Assert.Equal(new ControllerInfo(Full, ControllerSource.Gog), b); Assert.Equal(["steam:2", "gog:B"], log); log.Clear();
        var (c, _) = await f.FindAsync(null, "C", default); Assert.Equal(ControllerSource.Gog, c.Source); Assert.Equal(["gog:C"], log); // no AppID: Steam is not asked
        var none = new ControllerSupportFinder(Src([], "s", _ => U), Src([], "g", _ => U));
        Assert.Equal(ControllerInfo.Unknown, (await none.FindAsync("3", "D", default)).Info);
    }

    [Fact]
    public async Task EachSourceHasItsOwnBreaker()
    {
        var log = new List<string>();
        var f = new ControllerSupportFinder(Fail(log, "steam"), Src(log, "gog", _ => Full));
        var (i, _) = await f.FindAsync("1", "A", default);
        Assert.Equal(ControllerSource.Gog, i.Source); Assert.True(f.SteamOff); Assert.False(f.GogOff); Assert.False(f.Exhausted);
        await f.FindAsync("2", "B", default); Assert.Equal(["steam:1", "gog:A", "gog:B"], log); // Steam is not asked again
        var g = new ControllerSupportFinder(Src([], "s", a => Full), Fail([], "g"));
        Assert.Equal(ControllerSource.Steam, (await g.FindAsync("1", "A", default)).Info.Source);
        await g.FindAsync(null, "B", default); Assert.True(g.GogOff); Assert.False(g.SteamOff);
        await g.FindAsync(null, "C", default); Assert.True(g.GogOff);
        var both = new ControllerSupportFinder(Fail([], "s"), Fail([], "g"));
        Assert.Equal(ControllerInfo.Unknown, (await both.FindAsync("1", "A", default)).Info); Assert.True(both.Exhausted);
    }

    [Fact]
    public async Task QueryLimitSwitchesOnlyThatSourceOffAndCacheHitsDoNotCount()
    {
        var log = new List<string>();
        var f = new ControllerSupportFinder(Src(log, "steam", _ => U), Src(log, "gog", _ => U, cached: true), maxNetworkQueries: 2);
        await f.FindAsync("1", "A", default); Assert.False(f.SteamOff);
        await f.FindAsync("2", "B", default); Assert.True(f.SteamOff); Assert.False(f.GogOff); // 2 network calls = limit
        for (int i = 0; i < 5; i++) await f.FindAsync(null, "N" + i, default);
        Assert.False(f.GogOff); // answers from cache never reach the limit
    }

    [Fact]
    public async Task CancellationPropagatesAndIsNotAFailure()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var f = new ControllerSupportFinder((_, ct) => Task.FromCanceled<(StoreControllerSupport, bool)>(ct), Src([], "g", _ => Full));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.FindAsync("1", "A", cts.Token));
        Assert.False(f.SteamOff);
    }

    [Fact]
    public void IdentityFollowsTheAppIdOrTheFoldedTitle()
    {
        Assert.Equal("steam:10", ControllerSupportFinder.Identity("10", "Whatever"));
        Assert.Equal(ControllerSupportFinder.Identity(null, "Hollow Knight"), ControllerSupportFinder.Identity(null, "hollow-knight™"));
        Assert.NotEqual(ControllerSupportFinder.Identity(null, "Hollow Knight"), ControllerSupportFinder.Identity(null, "Hollow Knight 2")); // a rename is a new lookup
    }

    [Fact]
    public void TooltipAndCardNameTheSourceAndTheUsersMarkPrevails()
    {
        var mark = new GameProfile { AcceptsController = true };
        Assert.Equal("Controle conectado · o jogo aceita controle\nSegundo a loja da Steam", ControllerCover.BadgeText(null, true, Full, true, ControllerSource.Steam));
        Assert.Equal("Controle conectado · o jogo aceita controle\nSegundo a GOG", ControllerCover.BadgeText(null, false, Full, true, ControllerSource.Gog));
        Assert.Equal("Controle conectado · o jogo aceita controle\nVocê marcou", ControllerCover.BadgeText(mark, true, Full, true, ControllerSource.Steam));
        Assert.Equal("Segundo a GOG", ControllerCover.SourceLabel(null, Full, ControllerSource.Gog));
        Assert.Null(ControllerCover.SourceLabel(null, U, ControllerSource.None));
    }

    [Fact]
    public void NoControllerLookupIsStartedByPaintingACover()
    {
        // Source guard: the old trigger (cover painting) must stay gone; lookups start only from the library scan.
        string src = File.ReadAllText(Path.Combine(FindRoot(), "src", "Ilmenyx.Desktop", "LauncherPage.cs"));
        int art = src.IndexOf("private Bitmap? ArtFor(", StringComparison.Ordinal);
        Assert.True(art > 0);
        Assert.DoesNotContain("ControllerSupport", src.Substring(art, 700));
        Assert.Contains("QueueControllerLookups();\n            Filter();", src.Replace("\r\n", "\n"));
    }

    private static string FindRoot() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (d is not null && !File.Exists(Path.Combine(d.FullName, "Ilmenyx.slnx"))) d = d.Parent; return d?.FullName ?? throw new InvalidOperationException("repo root"); }

    [Fact]
    public void FilterNeedsTheRuleButNotAPad()
    {
        var steam = new LibGame("Steam", "1", "A", ""); var manual = new LibGame("Manual", "x", "B", "");
        bool Uses(LibGame g) => g.Key == steam.Key;
        Assert.True(GameFilters.Matches(steam, GameFilter.Controller, usesController: Uses));
        Assert.False(GameFilters.Matches(manual, GameFilter.Controller, usesController: Uses));
        Assert.False(GameFilters.Matches(steam, GameFilter.Controller)); // no rule given: nothing qualifies
        Assert.True(GameFilters.Matches(manual, GameFilter.All));
    }
}
