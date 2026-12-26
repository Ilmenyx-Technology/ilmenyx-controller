// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.ComponentModel;
using System.Diagnostics;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Xunit;
using static Ilmenyx.Platform.Windows.FrameSource;

namespace Ilmenyx.Tests;

/// <summary>FPS measured on Windows: what counts as a frame and the permission. Nothing here starts a trace, asks for administrator or opens a game.</summary>
public sealed class WindowsFpsTests
{
    private const long Second = 10_000_000;
    private static FrameCounter Counter(params int[] pids) { var c = new FrameCounter(Second); c.Track(pids); return c; }

    /// <summary>Frames at a steady rate from <paramref name="from"/> for <paramref name="seconds"/>.</summary>
    private static IEnumerable<long> Steady(double fps, double seconds, double from = 0) => Enumerable.Range(0, (int)(fps * seconds)).Select(i => (long)((from + i / fps) * Second));

    private static void Show(FrameCounter c, FrameSource source, long time, int pid = 1, ulong chain = 9, uint flags = 0, uint result = 0)
    {
        if (source == Kernel) { c.Kernel(pid, chain, result, time); return; }
        c.Begin(source, pid, pid * 10, chain, flags, time); c.End(source, pid, pid * 10, result);
    }

    [Fact]
    public void SteadyGameGivesItsRateAndTheRulesOfTheLinuxMeasurement()
    {
        var c = Counter(1);
        foreach (var t in Steady(53, 120)) Show(c, Dxgi, t);
        var r = c.Result("Placa")!;
        Assert.Equal(53, r.TypicalFps, 1); Assert.Equal(53, r.Low1Fps, 0.5); Assert.Equal("Placa", r.Gpu); Assert.Null(r.CappedAt);
        Assert.InRange(r.ValidSeconds, 95, 98); // 120 s without the first 20 and the last 3
        var few = Counter(1); foreach (var t in Steady(60, 80)) Show(few, Dxgi, t);
        Assert.Null(few.Result(null)); // under 60 valid seconds
        Assert.Null(Counter(1).Result(null));
    }

    [Fact]
    public void TheSameFrameSeenByTwoSourcesCountsOnce()
    {
        var c = Counter(1);
        foreach (var t in Steady(60, 100)) { Show(c, Dxgi, t); Show(c, Kernel, t + 1000); }
        Assert.Equal(60, c.Result(null)!.TypicalFps, 1);
        var nine = Counter(1); foreach (var t in Steady(60, 100)) { Show(nine, D3d9, t); Show(nine, Kernel, t + 1000); }
        Assert.Equal(60, nine.Result(null)!.TypicalFps, 1);
        var gl = Counter(1); foreach (var t in Steady(75, 100)) Show(gl, Kernel, t); // OpenGL or Vulkan: only the kernel sees it
        foreach (var t in Steady(2, 100)) Show(gl, Dxgi, t);                         // and a small DXGI window of an overlay does not take its place
        Assert.Equal(75, gl.Result(null)!.TypicalFps, 1);
    }

    [Theory]
    [InlineData(1u, 0u)]          // DXGI_PRESENT_TEST
    [InlineData(0u, 0x087A0001u)] // DXGI_STATUS_OCCLUDED
    [InlineData(0u, 0x08760878u)] // S_PRESENT_OCCLUDED
    [InlineData(0u, 0x887A000Au)] // DXGI_ERROR_WAS_STILL_DRAWING
    public void PresentsThatShowNothingAreNotFrames(uint flags, uint result)
    {
        var c = Counter(1);
        foreach (var t in Steady(50, 100)) { Show(c, Dxgi, t); Show(c, Dxgi, t + 1000, flags: flags, result: result); }
        Assert.Equal(50, c.Result(null)!.TypicalFps, 1);
    }

    [Fact]
    public void OtherProgramsAreIgnoredAndTheGameWinsOverItsLauncher()
    {
        var c = Counter(1);
        foreach (var t in Steady(144, 200)) Show(c, Dxgi, t, pid: 99);   // not the game's
        foreach (var t in Steady(30, 100)) Show(c, Dxgi, t, pid: 1);     // launcher
        c.Track([2]);                                                    // the game takes over; the launcher closed
        foreach (var t in Steady(90, 100, from: 100)) Show(c, Dxgi, t, pid: 2);
        var r = c.Result(null)!;
        Assert.Equal(90, r.TypicalFps, 1); Assert.InRange(r.ValidSeconds, 75, 78); // the 20 s start over with the game's own process
    }

    [Fact]
    public void SwapChainsSideBySideAreNotAddedAndANewOneContinuesTheSession()
    {
        var c = Counter(1);
        foreach (var t in Steady(60, 60)) { Show(c, Dxgi, t, chain: 1); Show(c, Dxgi, t + 1000, chain: 7); }
        foreach (var t in Steady(60, 65, from: 61)) Show(c, Dxgi, t, chain: 2); // resolution changed
        var r = c.Result(null)!;
        Assert.Equal(60, r.TypicalFps, 1); Assert.InRange(r.ValidSeconds, 99, 104);
    }

    [Fact]
    public void RecordsOutOfOrderAndMissingEndsDoNotChangeTheRate()
    {
        var c = Counter(1); var times = Steady(60, 100).ToList();
        for (int i = 0; i + 20 < times.Count; i += 20) times.Reverse(i, 20); // a processor's buffer delivered late
        foreach (var t in times) Show(c, Kernel, t);
        var r = c.Result(null)!; Assert.Equal(60, r.TypicalFps, 1); Assert.Equal(0, r.Stalls);
        var lost = Counter(1); int n = 0;
        foreach (var t in Steady(60, 100)) { lost.Begin(Dxgi, 1, 10, 9, 0, t); if (n++ % 7 != 0) lost.End(Dxgi, 1, 10, 0); }
        Assert.Equal(60, lost.Result(null)!.TypicalFps, 1);
    }

    [Fact]
    public void LoadingAndMinimisedTimeStayOutOfTheNumber()
    {
        var c = Counter(1);
        foreach (var t in Steady(60, 60).Concat(Steady(60, 60, from: 360))) Show(c, Dxgi, t); // five minutes with nothing on screen
        var r = c.Result(null)!;
        Assert.Equal(60, r.TypicalFps, 1); Assert.Equal(1, r.Stalls); Assert.InRange(r.ValidSeconds, 95, 100);
    }

    [Fact]
    public void AFewLostRecordsAreFineAndManyDiscardTheSession()
    {
        var c = Counter(1);
        foreach (var t in Steady(60, 100)) Show(c, Dxgi, t); // 12000 records
        c.Lost = 100; Assert.False(c.TooManyLost); Assert.NotNull(c.Result(null));
        c.Lost = 200; Assert.True(c.TooManyLost); Assert.Null(c.Result(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LauncherMeasuresFollowsTheProcessAndAlwaysEndsTheTrace(bool cancel)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ilx-fps"), exe = Path.Combine(dir, "g.exe"), helper = Path.Combine(dir, "h.exe");
        int polls = 0, ended = 0; FrameCounter? counter = null; using var cts = new CancellationTokenSource();
        var launcher = new WindowsGameLauncher
        {
            PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 3, Start = _ => null,
            RunningProcesses = () =>
            {
                polls++;
                if (polls == 3) { foreach (var t in Steady(60, 100)) { Show(counter!, Dxgi, t, pid: 5); Show(counter!, Dxgi, t, pid: 6); } if (cancel) cts.Cancel(); }
                return polls <= 3 ? [(5, exe), (77, @"Z:\outro\x.exe")] : [];
            },
            MeasureFrames = c => { counter = c; return new End(() => ended++); },
        };
        var log = new List<string>(); var game = new LibGame("Steam", "1", "Jogo", dir);
        var run = launcher.RunAsync(game, new GameProfile { Res = "1920x1080", GfxPreset = "Alto", Helpers = [] }, "", log.Add, _ => { }, cts.Token);
        if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run); Assert.Equal(1, ended); return; }
        var s = (await run)!;
        Assert.Equal(1, ended); Assert.True(s.IsValid); Assert.Equal((60, "1920x1080", "Alto"), (Math.Round(s.AvgFps), s.Resolution, s.Preset));
        Assert.Contains(log, l => l.Contains("medindo o FPS")); Assert.Contains(log, l => l.Contains("Medido: 60 FPS"));
        Assert.Single(FpsHistory.Build([s], "Jogo"));
        // Without the permission, or with Medir FPS off, the game opens and closes with nothing said.
        foreach (bool on in new[] { true, false })
        {
            polls = 10; log.Clear(); int asked = 0, left = 2;
            var quiet = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 3, Start = _ => null, RunningProcesses = () => left-- > 0 ? [(5, exe)] : [], MeasureFrames = _ => { asked++; return null; } };
            Assert.Null(await quiet.RunAsync(game, new GameProfile { MeasureFps = on }, "", log.Add, _ => { }, CancellationToken.None));
            Assert.Equal(on ? 1 : 0, asked); Assert.DoesNotContain(log, l => l.Contains("FPS") || l.Contains("registrada"));
        }
    }

    private sealed class End(Action done) : IDisposable { public void Dispose() => done(); }

    // ---- permission ----

    private const string Me = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    [Theory]
    [InlineData(5u, false, false, FpsPermission.Missing)]
    [InlineData(5u, false, true, FpsPermission.SignOut)]  // added, but this sign-in started before
    [InlineData(0u, true, true, FpsPermission.Ready)]
    [InlineData(0u, false, false, FpsPermission.Ready)]   // running as administrator
    [InlineData(5u, true, true, FpsPermission.Refused)]
    public void StateComesFromTryingAndTheListsOnlyExplain(uint error, bool token, bool member, FpsPermission expected)
    {
        var p = new WindowsFpsPermission { Probe = () => error, InToken = () => token, IsMember = (_, _) => member, UserSid = () => Me, GroupName = () => "G" };
        Assert.Equal(new(expected, member, "G"), p.Read());
    }

    [Fact]
    public void CommandIsFixedAndOnlyTakesAnAccountSid()
    {
        if (!OperatingSystem.IsWindows()) return;
        var c = WindowsFpsPermission.Command(true, Me)!;
        Assert.Equal(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), c.FileName, ignoreCase: true);
        Assert.True(File.Exists(c.FileName)); Assert.True(Directory.Exists(Path.Combine(Path.GetDirectoryName(c.FileName)!, @"Modules\Microsoft.PowerShell.LocalAccounts")));
        Assert.True(c.UseShellExecute); Assert.Equal("runas", c.Verb);
        Assert.Contains($@"Microsoft.PowerShell.LocalAccounts\Add-LocalGroupMember -SID S-1-5-32-559 -Member {Me};", c.Arguments);
        Assert.Contains($@"\Remove-LocalGroupMember -SID S-1-5-32-559 -Member {Me};", WindowsFpsPermission.Command(false, Me)!.Arguments);
        Assert.NotNull(WindowsFpsPermission.Command(true, "S-1-12-1-1-2-3-4"));
        foreach (var bad in new[] { "", "Flavio", "S-1-1-0", "S-1-5-32-544", "S-1-5-18", Me + ";calc", Me + "\n", Me + "\";calc" }) Assert.Null(WindowsFpsPermission.Command(true, bad));
    }

    [Fact]
    public void ChangeReportsWhatReallyHappened()
    {
        int runs = 0;
        WindowsFpsPermission P(Func<int> run, bool? after, string sid = Me) => new() { UserSid = () => sid, GroupName = () => "G", IsMember = (_, s) => { Assert.Equal(sid, s); return after; }, Run = _ => { runs++; return run(); } };
        Assert.Equal(FpsPermissionChange.Done, P(() => 0, true).Change(true));
        Assert.Equal(FpsPermissionChange.Done, P(() => 1, true).Change(true)); // it was already there
        Assert.Equal(FpsPermissionChange.Done, P(() => 0, false).Change(false));
        Assert.Equal(FpsPermissionChange.Failed, P(() => 1, false).Change(true));
        Assert.Equal(FpsPermissionChange.Failed, P(() => 0, false).Change(true));
        Assert.Equal(FpsPermissionChange.Done, P(() => 0, null).Change(false)); // the list cannot be read: the command's own answer
        Assert.Equal(FpsPermissionChange.Cancelled, P(() => throw new Win32Exception(1223), false).Change(true));
        Assert.Equal(FpsPermissionChange.Failed, P(() => throw new Win32Exception(5), false).Change(true));
        runs = 0; Assert.Equal(FpsPermissionChange.Failed, P(() => 0, true, "x").Change(true)); Assert.Equal(0, runs);
    }

    [Fact]
    public void StoppingOnWindowsNeverMentionsMangoHud()
    {
        string text = StopTracking.Explain("Jogo", new GameProfile { MangoHud = true }, true, false, true, mangoHud: false);
        Assert.Contains("DESEMPENHO MEDIDO", text); Assert.DoesNotContain("MangoHud", text);
    }
}
