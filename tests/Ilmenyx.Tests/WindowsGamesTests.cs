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
            RunningPaths = () => ++polls is >= 2 and <= 3 ? [exe] : [], Start = psi => started = new(psi.FileName, psi.Arguments, psi.WorkingDirectory) };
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
        WindowsGameLauncher Launcher(int error) => new() { PollInterval = TimeSpan.FromMilliseconds(1), StartPolls = 1, RunningPaths = () => [],
            Start = psi => { shell.Add(psi.UseShellExecute); if (!psi.UseShellExecute) throw new System.ComponentModel.Win32Exception(error); } };
        await Launcher(740).RunAsync(game, new GameProfile(), "", _ => { }, _ => { }, CancellationToken.None);
        Assert.Equal([false, true], shell);
        shell.Clear();
        await Assert.ThrowsAsync<IOException>(() => Launcher(5).RunAsync(game, new GameProfile(), "", _ => { }, _ => { }, CancellationToken.None));
        Assert.Equal([false], shell); // any other failure is reported, never retried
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
