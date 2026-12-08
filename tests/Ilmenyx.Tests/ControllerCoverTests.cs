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
        Assert.Equal("Controle conectado · o jogo aceita controle", ControllerCover.BadgeText(accepts, false, U, true));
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

    [Fact]
    public async Task StoreSupportIsCachedForAWeekAndSendsOnlyTheAppId()
    {
        var h = new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent("{\"1245620\":{\"success\":true,\"data\":{\"controller_support\":\"full\"}}}") });
        var now = DateTime.UtcNow; // the cache file carries the real write time, so the fake clock starts from the real one
        var online = new CompatOnline(dir, h, () => now);
        var (s, cached) = await online.ControllerSupportAsync("1245620");
        Assert.Equal(StoreControllerSupport.Full, s); Assert.False(cached);
        Assert.Equal("https://store.steampowered.com/api/appdetails?appids=1245620&filters=controller_support", h.Urls.Single());
        var (s2, cached2) = await new CompatOnline(dir, h, () => now.AddDays(6)).ControllerSupportAsync("1245620");
        Assert.Equal(StoreControllerSupport.Full, s2); Assert.True(cached2); Assert.Single(h.Urls);
        await new CompatOnline(dir, h, () => now.AddDays(8)).ControllerSupportAsync("1245620"); Assert.Equal(2, h.Urls.Count); // expired
        await Assert.ThrowsAsync<ArgumentException>(() => online.ControllerSupportAsync("1/../x"));
    }

    [Fact]
    public async Task OfflineIsNotCachedAsAnAnswer()
    {
        var h = new Fake(_ => new(HttpStatusCode.TooManyRequests));
        var online = new CompatOnline(dir, h);
        await Assert.ThrowsAsync<HttpRequestException>(() => online.ControllerSupportAsync("10"));
        Assert.False(File.Exists(Path.Combine(dir, "online", "ctrl-10.json")));
    }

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
