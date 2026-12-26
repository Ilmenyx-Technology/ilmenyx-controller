// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class WindowsGamesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ilmenyx-win-" + Guid.NewGuid().ToString("N"));
    public WindowsGamesTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }
    private string Dir(params string[] parts) { string p = Path.Combine([root, .. parts]); Directory.CreateDirectory(p); return p; }
    private static string Json(string s) => s.Replace("\\", "\\\\");

    [Fact]
    public void RiotListsOnlyProductsWhoseYamlAndFolderExist()
    {
        string data = Dir("Riot"), client = Path.Combine(Dir("RC"), "RiotClientServices.exe"); File.WriteAllText(client, "x");
        File.WriteAllText(Path.Combine(data, "RiotClientInstalls.json"), $"{{\"rc_default\": \"{Json(client)}\"}}");
        string lol = Dir("Games", "League of Legends"), val = Path.Combine(root, "Games", "Gone");
        void Product(string id, string install)
        {
            string d = Dir("Riot", "Metadata", id);
            File.WriteAllText(Path.Combine(d, id + ".product_settings.yaml"), $"patchline: \"x\"\nproduct_install_full_path: \"{install.Replace('\\', '/')}\"\nother: 1\n");
        }
        Product("league_of_legends.live", lol); Product("valorant.live", val); Dir("Riot", "Metadata", "lion.live"); // no yaml
        var games = WindowsGameLibrary.Riot(data).ToList();
        var g = Assert.Single(games);
        Assert.Equal("League of Legends", g.Name); Assert.Equal("Riot", g.Store); Assert.Equal(client, g.ExePath); Assert.Equal(Path.GetFullPath(lol), Path.GetFullPath(g.InstallDir));
        Assert.Equal("--launch-product=league_of_legends --launch-patchline=live", g.Args);
        Assert.Equal(GameFilter.Windows, GameFilters.Of(g));
    }

    [Fact]
    public void RiotWithoutClientFileListsNothing() => Assert.Empty(WindowsGameLibrary.Riot(Dir("none")));

    [Fact]
    public void EpicManifestGivesLaunchUriAndExe()
    {
        string manifests = Dir("Manifests"), install = Dir("Epic", "Fortnite");
        File.WriteAllText(Path.Combine(manifests, "a.item"), $"{{\"DisplayName\":\"Fortnite\",\"InstallLocation\":\"{Json(install)}\",\"LaunchExecutable\":\"bin\\\\f.exe\",\"AppName\":\"Fn\",\"CatalogNamespace\":\"ns\",\"CatalogItemId\":\"it\"}}");
        File.WriteAllText(Path.Combine(manifests, "bad.item"), "{ not json");
        File.WriteAllText(Path.Combine(manifests, "gone.item"), "{\"DisplayName\":\"Gone\",\"InstallLocation\":\"C:\\\\nope-xyz\",\"AppName\":\"G\"}");
        var g = Assert.Single(WindowsGameLibrary.Epic(manifests));
        Assert.Equal("Fortnite", g.Name); Assert.Equal("Fn", g.Id);
        Assert.Equal("com.epicgames.launcher://apps/ns%3Ait%3AFn?action=launch&silent=true", g.LaunchUri);
        Assert.EndsWith(Path.Combine("bin", "f.exe"), g.ExePath);
    }

    [Fact]
    public void GogEntriesNeedAnExistingFolder()
    {
        string ok = Dir("GOG", "Witcher");
        var games = WindowsGameLibrary.Gog([new GogEntry("1", "Witcher", ok, null), new GogEntry("2", "Gone", Path.Combine(root, "nope"), null)]).ToList();
        Assert.Equal("Witcher", Assert.Single(games).Name);
    }

    [Fact]
    public async Task SteamIsReadFromLibraryFoldersAndManifests()
    {
        string steam = Dir("Steam"), second = Dir("Lib2");
        Dir("Steam", "steamapps"); Dir("Lib2", "steamapps", "common", "Portal");
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\"\n{\n\"0\"\n{\n\"path\"\t\"" + steam.Replace("\\", "\\\\") + "\"\n}\n\"1\"\n{\n\"path\"\t\"" + second.Replace("\\", "\\\\") + "\"\n}\n}\n");
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_400.acf"), "\"AppState\"\n{\n\"appid\"\t\"400\"\n\"name\"\t\"Portal\"\n\"installdir\"\t\"Portal\"\n\"StateFlags\"\t\"4\"\n}\n");
        var lib = new WindowsGameLibrary(() => [steam], Dir("ProgramData"), () => []);
        var games = await lib.ScanAsync([]);
        var g = Assert.Single(games);
        Assert.Equal("Steam", g.Store); Assert.Equal("400", g.Id); Assert.True(g.IsSteam);
        Assert.Equal([steam], lib.SteamRoots());
    }

    [Fact]
    public async Task CustomProgramsAreListedOnlyWhenTheExeExists()
    {
        string exe = Path.Combine(Dir("Mine"), "game.exe"); File.WriteAllText(exe, "x");
        var lib = new WindowsGameLibrary(() => [], Dir("PD"), () => []);
        var games = await lib.ScanAsync([new CustomGame { Name = "Mine", Exe = exe }, new CustomGame { Name = "Gone", Exe = Path.Combine(root, "x.exe") }]);
        Assert.Equal("Mine", Assert.Single(games).Name);
    }

    [Fact]
    public async Task LauncherFollowsTheGameProcessAndNeverKillsIt()
    {
        string install = Dir("G"), exe = Path.Combine(install, "g.exe"); File.WriteAllText(exe, "x");
        var game = new LibGame("Manual", exe, "G", install, exe);
        int polls = 0; ProcessStartInfo_? started = null;
        var launcher = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 5,
            RunningProcesses = () => ++polls is >= 2 and <= 3 ? [(1, exe)] : [], Start = psi => { started = new(psi.FileName, psi.Arguments, psi.WorkingDirectory); return null; } };
        var log = new List<string>();
        Assert.Null(await launcher.RunAsync(game, new GameProfile { Extra = "-w" }, "", log.Add, _ => { }, CancellationToken.None));
        Assert.Equal(new ProcessStartInfo_(exe, "-w", install), started);
        Assert.Contains(log, l => l.Contains("em execução")); Assert.Contains(log, l => l.Contains("encerrado"));
    }

    private sealed record ProcessStartInfo_(string File, string Args, string Dir);

    [Fact]
    public async Task GameMarkedRunAsAdministratorIsRetriedThroughTheShell()
    {
        if (!OperatingSystem.IsWindows()) return;
        string exe = Environment.ProcessPath!; var shell = new List<bool>();
        var game = new LibGame("Manual", exe, "Jogo", Path.GetDirectoryName(exe)!, exe);
        WindowsGameLauncher Launcher(int error) => new() { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 1, RunningProcesses = () => [],
            Start = psi => { shell.Add(psi.UseShellExecute); if (!psi.UseShellExecute) throw new System.ComponentModel.Win32Exception(error); return null; } };
        await Launcher(740).RunAsync(game, new GameProfile(), "", _ => { }, _ => { }, CancellationToken.None);
        Assert.Equal([false, true], shell);
        shell.Clear();
        await Assert.ThrowsAsync<IOException>(() => Launcher(5).RunAsync(game, new GameProfile(), "", _ => { }, _ => { }, CancellationToken.None));
        Assert.Equal([false], shell); // any other failure is reported, never retried
    }

    [Fact]
    public async Task ProgramsGetTheGraphicsArgumentsOfTheProfileButTheRiotClientDoesNot()
    {
        string exe = Path.Combine(Dir("Args"), "g.exe"); File.WriteAllText(exe, "x");
        var args = new List<string>();
        var launcher = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 1, RunningProcesses = () => [], Start = psi => { args.Add(psi.Arguments); return null; } };
        var profile = new GameProfile { Style = "unity", WinMode = "full", Res = "1920x1080", Extra = @"-log C:\a\b.txt" };
        foreach (var store in new[] { "GOG", "Riot" })
            await launcher.RunAsync(new LibGame(store, "1", "G", Path.GetDirectoryName(exe)!, exe, null, "--x"), profile, "", _ => { }, _ => { }, CancellationToken.None);
        Assert.Equal([@"--x -screen-fullscreen 1 -screen-width 1920 -screen-height 1080 -log C:\a\b.txt", @"--x -log C:\a\b.txt"], args);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HelpersStartBeforeTheGameAndOnlyTheMarkedOnesClose(bool cancel)
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = Dir("Helpers" + cancel), exe = Path.Combine(dir, "g.exe"), close = Path.Combine(dir, "close.exe"), keep = Path.Combine(dir, "keep.exe");
        File.WriteAllText(exe, "x");
        foreach (var f in new[] { close, keep }) File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), f);
        var order = new List<string>(); var ids = new Dictionary<string, int>(); using var cts = new CancellationTokenSource();
        var launcher = new WindowsGameLauncher { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 1,
            RunningProcesses = () => { if (cancel) cts.Cancel(); return []; },
            Start = psi =>
            {
                order.Add(Path.GetFileName(psi.FileName));
                if (psi.FileName == exe) return null;
                psi.CreateNoWindow = true;
                var p = System.Diagnostics.Process.Start(psi)!; ids[psi.FileName] = p.Id; return p;
            } };
        var profile = new GameProfile { Helpers = [new() { Path = close, Args = "-n 30 127.0.0.1" }, new() { Path = keep, Args = "-n 30 127.0.0.1", CloseWithGame = false }] };
        try
        {
            var run = launcher.RunAsync(new LibGame("Manual", exe, "G", dir, exe), profile, "", _ => { }, _ => { }, cts.Token);
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run); else await run;
            Assert.Equal(["close.exe", "keep.exe", "g.exe"], order);
            var left = WindowsGameLauncher.FindPids(new LibGame("Manual", exe, "G", dir, exe), exe);
            Assert.Equal([ids[keep]], left);
        }
        finally
        {
            foreach (var id in WindowsGameLauncher.FindPids(new LibGame("Manual", exe, "G", dir, exe), exe)) { using var p = System.Diagnostics.Process.GetProcessById(id); p.Kill(); p.WaitForExit(5000); }
        }
    }

    [Fact]
    public void HelperLineKeepsWindowsPathsAndRawArguments()
    {
        if (!OperatingSystem.IsWindows()) return;
        string exe = Path.Combine(Dir("My Tools"), "tool.exe"), bat = Path.Combine(root, "a.bat"); File.WriteAllText(exe, "x"); File.WriteAllText(bat, "x");
        foreach (var (line, args) in new[] { (exe, ""), ($"\"{exe}\" -a \"b c\"", "-a \"b c\""), ($"{exe}  --dir C:\\x\\", "--dir C:\\x\\") })
        {
            var h = WindowsGameLibrary.ParseHelperLine(line);
            Assert.Equal((exe, args), (h!.Path, h.Args));
        }
        Assert.Null(WindowsGameLibrary.ParseHelperLine(bat));
        Assert.Null(WindowsGameLibrary.ParseHelperLine($"\"{exe}"));
        Assert.Null(WindowsGameLibrary.ParseHelperLine(""));
    }

    [Fact]
    public void SteamOptionsAreWrittenWithTheInjectedSteamAndRefusedWhileItRuns()
    {
        string steam = Dir("SteamCfg"), config = Path.Combine(Dir("SteamCfg", "userdata", "1", "config"), "localconfig.vdf");
        File.WriteAllText(config, "\"UserLocalConfigStore\"\n{\n}\n");
        bool running = true;
        var info = new Ilmenyx.Platform.Linux.SteamInfo(root, root: () => steam, isRunning: () => running);
        Assert.NotNull(info.SetLaunchOptions("400", "%command% -w 1"));
        Assert.Null(info.GetLaunchOptions("400"));
        running = false;
        Assert.Null(info.SetLaunchOptions("400", "%command% -w 1"));
        Assert.Equal("%command% -w 1", info.GetLaunchOptions("400"));
    }

    [Fact]
    public void WindowsSteamOptionsHaveNoLinuxPieces()
    {
        var p = new GameProfile { GpuHigh = true, MangoHud = true, GameMode = true, ProtonWayland = true, LowLatency = true, WinMode = "window", Extra = "-novid" };
        Assert.Equal("%command% -windowed -novid", GameLaunchOptions.BuildWindowsSteamOptions(p));
        Assert.Equal("", GameLaunchOptions.BuildWindowsSteamOptions(new GameProfile { GameMode = true }));
    }

    [Fact]
    public async Task CloseFindsAndEndsOnlyTheProgramsOfTheGameFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        string install = Dir("CloseMe"), exe = Path.Combine(install, "g.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var game = new LibGame("Manual", exe, "G", install, exe);
            Assert.Equal([p.Id], WindowsGameLauncher.FindPids(game, exe));
            Assert.False(WindowsGameLauncher.IgnoresCloseRequest(game, exe)); // same rights as this process
            await WindowsGameLauncher.CloseProcessAsync(p.Id, true, CancellationToken.None);
            Assert.True(p.WaitForExit(5000));
            Assert.Empty(WindowsGameLauncher.FindPids(game, exe));
            await WindowsGameLauncher.CloseProcessAsync(p.Id, false, CancellationToken.None); // already gone: not an error
        }
        finally { if (!p.HasExited) p.Kill(); }
    }

    [Fact]
    public void ProcessPathsSeesThisProcess()
    {
        if (OperatingSystem.IsWindows()) Assert.Contains(Environment.ProcessPath!, WindowsGameLauncher.ProcessPaths(), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SingleInstanceHandsOffTheMessage()
    {
        if (!OperatingSystem.IsWindows()) return;
        string name = "-test" + Guid.NewGuid().ToString("N");
        var got = new TaskCompletionSource<string>(); using var cts = new CancellationTokenSource();
        WindowsSingleInstance.Listen(name, m => got.TrySetResult(m), cts.Token);
        Assert.True(WindowsSingleInstance.TryHandOff(name, "play\nSteam:1"));
        Assert.Equal("play\nSteam:1", await got.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        cts.Cancel();
        Assert.False(WindowsSingleInstance.TryHandOff("-none" + Guid.NewGuid().ToString("N")));
    }
}
