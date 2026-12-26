// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class WindowsPowerPlanTests : IDisposable
{
    private static readonly Guid High = WindowsPowerPlan.HighPerformance, Balanced = WindowsPowerPlan.Balanced, Best = WindowsPowerPlan.BestPerformance, Other = Guid.NewGuid();
    private readonly string root = Path.Combine(Path.GetTempPath(), "ilmenyx-power-" + Guid.NewGuid().ToString("N"));
    private string State => Path.Combine(root, "power-restore.json");
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private sealed class Fake(bool hasHigh) : IPowerSchemes
    {
        public Guid Scheme = Balanced, Mode = Guid.Empty;
        public bool Refuse, NoOverlay, Missing;
        public int Sets;
        public IReadOnlyList<Guid> Schemes() => hasHigh ? [Balanced, High] : [Balanced, Other];
        public Guid? Active() => Missing ? throw new EntryPointNotFoundException() : Scheme;
        public bool SetActive(Guid scheme) { if (Refuse) return false; Sets++; Scheme = scheme; return true; }
        public Guid? Overlay() => NoOverlay ? null : Mode;
        public bool SetOverlay(Guid overlay) { if (Refuse) return false; Sets++; Mode = overlay; return true; }
    }

    private WindowsPowerPlan Plan(Fake f) => new(f, State);

    [Fact]
    public void HighPerformanceSchemeIsActivatedAndThePreviousOneComesBack()
    {
        var f = new Fake(true) { Scheme = Other };
        var game = Plan(f).Raise();
        Assert.NotNull(game); Assert.Equal(High, f.Scheme); Assert.True(File.Exists(State));
        game.Dispose(); game.Dispose();
        Assert.Equal(Other, f.Scheme); Assert.False(File.Exists(State)); Assert.Equal(2, f.Sets);
    }

    [Fact]
    public void WithoutTheSchemeBalancedUsesThePowerMode()
    {
        var f = new Fake(false);
        var game = Plan(f).Raise();
        Assert.Equal((Balanced, Best), (f.Scheme, f.Mode));
        game!.Dispose();
        Assert.Equal((Balanced, Guid.Empty), (f.Scheme, f.Mode)); Assert.False(File.Exists(State));
    }

    [Fact]
    public void NothingIsTouchedWhenThereIsNothingToActivate()
    {
        foreach (var f in new[] { new Fake(false) { Scheme = Other }, new Fake(false) { NoOverlay = true }, new Fake(false) { Refuse = true }, new Fake(true) { Refuse = true }, new Fake(true) { Missing = true } })
        {
            Assert.Null(Plan(f).Raise());
            Assert.Equal(0, f.Sets); Assert.False(File.Exists(State));
        }
    }

    [Fact]
    public void AlreadyHighIsLeftAlone()
    {
        foreach (var f in new[] { new Fake(true) { Scheme = High }, new Fake(false) { Mode = Best } })
        {
            var game = Plan(f).Raise();
            Assert.NotNull(game); Assert.False(File.Exists(State));
            game.Dispose();
            Assert.Equal(0, f.Sets);
        }
    }

    [Fact]
    public void WithoutTheRestoreFileNothingChanges()
    {
        Directory.CreateDirectory(State); // a folder where the file should go: the write fails
        var f = new Fake(true);
        Assert.Null(Plan(f).Raise());
        Assert.Equal(0, f.Sets);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheLastGameToCloseRestores(bool hasHigh)
    {
        var f = new Fake(hasHigh);
        var plan = Plan(f);
        var a = plan.Raise()!; var b = plan.Raise()!;
        plan.RestoreLeftover(); // a live session is not a leftover
        a.Dispose();
        Assert.Equal(hasHigh ? (High, Guid.Empty) : (Balanced, Best), (f.Scheme, f.Mode));
        b.Dispose();
        Assert.Equal((Balanced, Guid.Empty), (f.Scheme, f.Mode));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChangeByTheUserIsRespected(bool hasHigh)
    {
        var f = new Fake(hasHigh);
        var game = Plan(f).Raise()!;
        var chosen = Guid.NewGuid();
        if (hasHigh) f.Scheme = chosen; else f.Mode = chosen;
        game.Dispose();
        Assert.Equal(chosen, hasHigh ? f.Scheme : f.Mode); Assert.False(File.Exists(State));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LeftoverOfACrashIsUndoneOnTheNextStart(bool hasHigh)
    {
        var f = new Fake(hasHigh);
        Plan(f).Raise(); // never disposed: the process died
        f.Refuse = true;
        Plan(f).RestoreLeftover();
        Assert.True(File.Exists(State)); // refused: tried again later
        f.Refuse = false;
        Plan(f).RestoreLeftover();
        Assert.Equal((Balanced, Guid.Empty), (f.Scheme, f.Mode)); Assert.False(File.Exists(State));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{}")]
    public void ACorruptRestoreFileIsIgnored(string content)
    {
        Directory.CreateDirectory(root); File.WriteAllText(State, content);
        var f = new Fake(true) { Scheme = High };
        Plan(f).RestoreLeftover();
        Assert.Equal(0, f.Sets); Assert.False(File.Exists(State));
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("error")]
    [InlineData("cancel")]
    [InlineData("undetected")]
    public async Task LauncherRaisesBeforeTheGameAndAlwaysRestores(string end)
    {
        Directory.CreateDirectory(root);
        string exe = Path.Combine(root, "g.exe"); File.WriteAllText(exe, "x");
        var f = new Fake(true); using var cts = new CancellationTokenSource(); int polls = 0; Guid? atStart = null;
        var launcher = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 3, PowerPlan = Plan(f),
            RunningProcesses = () => { if (end == "cancel") cts.Cancel(); return end != "undetected" && ++polls <= 2 ? [(1, exe)] : []; },
            Start = _ => { atStart = f.Scheme; return end == "error" ? throw new System.ComponentModel.Win32Exception(5) : null; } };
        var log = new List<string>();
        Task Run() => launcher.RunAsync(new LibGame("Manual", exe, "G", root, exe), new GameProfile { HighPerfPlan = true }, "", log.Add, _ => { }, cts.Token);
        if (end == "error") await Assert.ThrowsAsync<IOException>(Run);
        else if (end == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(Run);
        else await Run();
        Assert.Equal(High, atStart); Assert.Equal(Balanced, f.Scheme); Assert.False(File.Exists(State));
        if (end == "ok") Assert.Contains(log, l => l.Contains(" em execução") && l.Contains(L.T(" · perfil Alto desempenho")));
    }

    [Fact]
    public async Task LauncherOpensTheGameWhenThePowerCannotBeRaised()
    {
        Directory.CreateDirectory(root);
        string exe = Path.Combine(root, "g.exe"); File.WriteAllText(exe, "x");
        int started = 0, polls = 0; var log = new List<string>();
        var launcher = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 3, PowerPlan = Plan(new Fake(true) { Refuse = true }),
            RunningProcesses = () => ++polls <= 2 ? [(1, exe)] : [], Start = _ => { started++; return null; } };
        await launcher.RunAsync(new LibGame("Manual", exe, "G", root, exe), new GameProfile { HighPerfPlan = true }, "", log.Add, _ => { }, CancellationToken.None);
        Assert.Equal(1, started);
        Assert.Contains(L.T("Não consegui ativar o perfil Alto desempenho."), log);
        Assert.DoesNotContain(log, l => l.Contains(L.T(" · perfil Alto desempenho")));
    }
}
