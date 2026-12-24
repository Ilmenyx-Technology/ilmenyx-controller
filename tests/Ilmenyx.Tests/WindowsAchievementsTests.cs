// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class WindowsAchievementsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ilmenyx-ach-" + Guid.NewGuid().ToString("N"));
    public WindowsAchievementsTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [Fact]
    public void WindowsEmulatorSavesAreTheSixKnownFoldersWithoutAPrefix()
    {
        var files = AchievementFiles.WindowsSaveFiles("480", @"C:\Pub", @"C:\Roam");
        Assert.Equal(
        [
            Path.Combine(@"C:\Pub", "Documents", "Steam", "CODEX", "480", "achievements.ini"),
            Path.Combine(@"C:\Pub", "Documents", "Steam", "RUNE", "480", "achievements.ini"),
            Path.Combine(@"C:\Roam", "Steam", "CODEX", "480", "achievements.ini"),
            Path.Combine(@"C:\Roam", "Goldberg SteamEmu Saves", "480", "achievements.json"),
            Path.Combine(@"C:\Roam", "GSE Saves", "480", "achievements.json"),
            Path.Combine(@"C:\Roam", "EMPRESS", "480", "remote", "480", "achievements.json"),
        ], files);
    }

    [Fact]
    public void SteamGameFindsItsStatsFilesInAnyRootShape()
    {
        string stats = Path.Combine(root, "Steam", "appcache", "stats"); Directory.CreateDirectory(stats);
        File.WriteAllBytes(Path.Combine(stats, "UserGameStatsSchema_480.bin"), [1]); File.WriteAllBytes(Path.Combine(stats, "UserGameStats_7_480.bin"), [1]);
        var g = new LibGame("Steam", "480", "Spacewar", root);
        var s = AchievementFiles.Find(g, null, [Path.Combine(root, "Steam")]);
        Assert.NotNull(s); Assert.Equal(AchievementOrigin.Steam, s!.Origin);
        Assert.Equal(Path.Combine(stats, "UserGameStats_7_480.bin"), Assert.Single(s.Files));
    }

    [Fact]
    public void RunningIsDecidedByTheInstallFolderOrTheExecutableFolder()
    {
        string install = Path.Combine(root, "Games", "Hollow Knight"), other = Path.Combine(root, "Games", "Other");
        var steam = new LibGame("Steam", "1", "HK", install);
        Assert.True(WindowsGameLauncher.IsRunning(steam, null, () => [Path.Combine(install, "hollow_knight.exe")]));
        Assert.False(WindowsGameLauncher.IsRunning(steam, null, () => [Path.Combine(other, "x.exe"), install + " copy" + Path.DirectorySeparatorChar + "a.exe"]));
        var manual = new LibGame("Manual", Path.Combine(other, "cup.exe"), "Cup", "", Path.Combine(other, "cup.exe"));
        Assert.True(WindowsGameLauncher.IsRunning(manual, manual.ExePath, () => [Path.Combine(other, "cup.exe")]));
        Assert.False(WindowsGameLauncher.IsRunning(new LibGame("Manual", "x", "X", ""), null, () => [Path.Combine(other, "cup.exe")]));
    }

    [Fact]
    public void OverlayStyleAddsTheFiveFlagsAndKeepsTheRest()
    {
        if (!OperatingSystem.IsWindows()) return;
        long s = WindowsOverlay.OverlayStyle(0x100);
        Assert.Equal(0x100L | 0x8 | 0x20 | 0x80 | 0x80000 | 0x08000000, s);
    }

    [Fact]
    public void WindowsManualGameIsLabelledWithoutProton()
    {
        var g = new LibGame("Manual", @"C:\g\cup.exe", "Cup", "", @"C:\g\cup.exe");
        Assert.True(g.IsWindowsManual);
        Assert.Equal(OperatingSystem.IsWindows() ? "Windows" : "Windows · Proton", g.Subtitle);
    }
}

public sealed class BorderlessModeTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ilmenyx-bl-" + Guid.NewGuid().ToString("N"));
    public BorderlessModeTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private sealed class FakeRegistry(Dictionary<string, Dictionary<string, int>> keys) : IPrefsRegistry
    {
        public IReadOnlyDictionary<string, int> Dwords(string subKey) => keys.GetValueOrDefault(subKey) ?? [];
        public bool SetDword(string subKey, string name, int value) { if (!keys.TryGetValue(subKey, out var k)) return false; k[name] = value; return true; }
    }

    [Fact]
    public void UnityValueIsFoundByPrefixChangedAndRestored()
    {
        string game = Path.Combine(root, "Cuphead"); Directory.CreateDirectory(Path.Combine(game, "Cuphead_Data"));
        File.WriteAllText(Path.Combine(game, "Cuphead_Data", "app.info"), "Studio MDHR\nCuphead\n");
        var prefs = new Dictionary<string, int> { ["Screenmanager Fullscreen mode_h3630240806"] = 3, ["Screenmanager Is Fullscreen mode_h3981298716"] = 1, ["Other_h1"] = 9 };
        var reg = new FakeRegistry(new() { [@"Software\Studio MDHR\Cuphead"] = prefs });
        var r = BorderlessMode.Apply("Unity", Path.Combine(game, "Cuphead.exe"), reg);
        Assert.True(r.Done); Assert.Equal(1, prefs["Screenmanager Fullscreen mode_h3630240806"]); Assert.Equal(1, prefs["Screenmanager Is Fullscreen mode_h3981298716"]); Assert.Equal(9, prefs["Other_h1"]);
        BorderlessMode.Restore(r.Undo, reg);
        Assert.Equal(3, prefs["Screenmanager Fullscreen mode_h3630240806"]);
    }

    [Fact]
    public void OldUnityOnlyHasFullscreenOnOrOff()
    {
        string game = Path.Combine(root, "Old"); Directory.CreateDirectory(Path.Combine(game, "Cuphead_Data"));
        File.WriteAllText(Path.Combine(game, "Cuphead_Data", "app.info"), "Studio MDHR\nCuphead\n");
        const string name = "Screenmanager Is Fullscreen mode_h3981298716";
        var prefs = new Dictionary<string, int> { [name] = 0, ["Screenmanager Resolution Width_h182942802"] = 1280 };
        var reg = new FakeRegistry(new() { [@"Software\Studio MDHR\Cuphead"] = prefs });
        var r = BorderlessMode.Apply("Unity", Path.Combine(game, "Cuphead.exe"), reg);
        Assert.True(r.Done); Assert.Equal(1, prefs[name]); Assert.Equal(1280, prefs["Screenmanager Resolution Width_h182942802"]);
        BorderlessMode.Restore(r.Undo, reg);
        Assert.Equal(0, prefs[name]);
    }

    [Fact]
    public void UnityWithoutAStoredValueAsksToOpenTheGameOnce()
    {
        string game = Path.Combine(root, "G"); Directory.CreateDirectory(Path.Combine(game, "g_Data")); File.WriteAllText(Path.Combine(game, "g_Data", "app.info"), "A\nB\n");
        var r = BorderlessMode.Apply("Unity", Path.Combine(game, "g.exe"), new FakeRegistry(new() { [@"Software\A\B"] = [] }));
        Assert.False(r.Done); Assert.Empty(r.Undo); Assert.Contains("uma vez", r.Message);
    }

    [Fact]
    public void UnrealIniIsEditedAtomicallyWithABackupAndRestoredExactly()
    {
        string ini = Path.Combine(root, "Local", "Hades", "Saved", "Config", "WindowsNoEditor", "GameUserSettings.ini"); Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        string original = "[Other]\r\nFullscreenMode=2\r\n[/Script/Engine.GameUserSettings]\r\nFullscreenMode=0\r\nLastConfirmedFullscreenMode=0\r\nResolutionSizeX=1920\r\n";
        File.WriteAllText(ini, original);
        string exe = Path.Combine(root, "Game", "Hades", "Binaries", "Win64", "Hades-Win64-Shipping.exe");
        var r = BorderlessMode.Apply("Unreal", exe, new FakeRegistry([]), Path.Combine(root, "Local"));
        Assert.True(r.Done); Assert.Equal(2, r.Undo.Count);
        Assert.Equal("[Other]\r\nFullscreenMode=2\r\n[/Script/Engine.GameUserSettings]\r\nFullscreenMode=1\r\nLastConfirmedFullscreenMode=1\r\nResolutionSizeX=1920\r\n", File.ReadAllText(ini));
        Assert.Equal(original, File.ReadAllText(ini + ".ilmenyx-bak"));
        BorderlessMode.Restore(r.Undo, new FakeRegistry([]));
        Assert.Equal(original, File.ReadAllText(ini));
    }

    [Fact]
    public void UnknownEngineIsNotPossible()
    {
        var r = BorderlessMode.Apply(null, @"C:\g\x.exe", new FakeRegistry([]));
        Assert.False(r.Done); Assert.Empty(r.Undo); Assert.Contains("Janela sem bordas", r.Message);
        Assert.False(BorderlessMode.Apply("Godot", @"C:\g\x.exe", new FakeRegistry([])).Done);
    }
}
