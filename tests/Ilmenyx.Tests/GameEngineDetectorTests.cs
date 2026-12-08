// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GameEngineDetectorTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ilmenyx-engine-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    private string Make(string exeRelative, params string[] extra)
    {
        string exe = Path.Combine(root, exeRelative); Directory.CreateDirectory(Path.GetDirectoryName(exe)!); File.WriteAllText(exe, "");
        foreach (var e in extra) { string f = Path.Combine(root, e); if (e.EndsWith('/')) Directory.CreateDirectory(f); else { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, ""); } }
        return exe;
    }

    [Theory]
    [InlineData("Unreal", "unreal", "g/Game/Binaries/Win64/Foo-Win64-Shipping.exe")]
    [InlineData("Unreal", "unreal", "g/Game/Binaries/Win64/Foo.exe", "g/Engine/Binaries/")]
    [InlineData("Unreal", "unreal", "g/Foo.exe", "g/Content/Paks/pakchunk0.pak")]
    [InlineData("Unity", "unity", "g/Foo.exe", "g/UnityPlayer.dll")]
    [InlineData("Unity", "unity", "g/Foo.exe", "g/Foo_Data/globalgamemanagers")]
    [InlineData("Source", "source", "g/hl2.exe")]
    [InlineData("Source", "source", "g/bin/x64/game.exe", "g/bin/engine.dll", "g/mod/gameinfo.txt")]
    [InlineData("Source 2", "source", "g/game/bin/win64/cs2.exe", "g/game/bin/win64/engine2.dll")]
    [InlineData("Source 2", "source", "g/game/bin/win64/x.exe", "g/game/csgo/gameinfo.gi", "g/game/csgo/pak01_dir.vpk")]
    [InlineData("Godot", "none", "g/Foo.exe", "g/Foo.pck")]
    [InlineData("GameMaker", "none", "g/Foo.exe", "g/data.win")]
    [InlineData("RPG Maker", "none", "g/Game.exe", "g/Game.rgss3a")]
    [InlineData("RPG Maker", "none", "g/Game.exe", "g/www/js/rpg_core.js")]
    [InlineData("RPG Maker", "none", "g/Game.exe", "g/js/rmmz_core.js")]
    [InlineData("Ren'Py", "none", "g/Foo.exe", "g/renpy/")]
    [InlineData("Adobe AIR", "none", "g/Brawlhalla.exe", "g/META-INF/AIR/application.xml")]
    [InlineData("Adobe AIR", "none", "g/Brawlhalla.exe", "g/Adobe AIR/")]
    [InlineData("CryEngine", "none", "g/Bin64/Foo.exe", "g/Bin64/CrySystem.dll")]
    public void Recognises_each_engine_from_file_names(string name, string style, string exe, params string[] files)
    {
        var e = GameEngineDetector.Detect(Make(exe, files));
        Assert.NotNull(e); Assert.Equal(name, e!.Name); Assert.Equal(style, e.Style);
    }

    [Fact]
    public void Unknown_and_weak_evidence_give_null()
    {
        Assert.Null(GameEngineDetector.Detect(Make("a/Foo.exe")));
        Assert.Null(GameEngineDetector.Detect(Make("b/Foo.exe", "b/Engine/")));          // empty Engine folder proves nothing
        Assert.Null(GameEngineDetector.Detect(Make("c/Foo.exe", "c/Other.pck")));         // .pck must carry the exe name
        Assert.Null(GameEngineDetector.Detect(Make("d/Foo.exe", "d/bin/engine.dll")));    // engine.dll without gameinfo.txt
        Assert.Null(GameEngineDetector.Detect(Make("e/Foo.exe", "e/Content/Paks/readme.txt")));
        Assert.Null(GameEngineDetector.Detect(null)); Assert.Null(GameEngineDetector.Detect(""));
        Assert.Null(GameEngineDetector.Detect(Path.Combine(root, "missing", "Foo.exe")));
    }

    [Fact]
    public void Markers_too_far_up_are_ignored_and_links_are_not_followed()
    {
        Make("deep/Engine/Binaries/x"); string far = Make("deep/a/b/c/d/e/f/Foo.exe");
        Assert.Null(GameEngineDetector.Detect(far));
        string exe = Make("l/Foo.exe"); Directory.CreateDirectory(Path.Combine(root, "elsewhere"));
        File.WriteAllText(Path.Combine(root, "elsewhere", "data.win"), "");
        File.CreateSymbolicLink(Path.Combine(root, "l", "data.win"), Path.Combine(root, "elsewhere", "data.win"));
        Assert.Null(GameEngineDetector.Detect(exe));
    }

    [Fact]
    public void Engines_without_a_command_line_format_add_no_graphics_arguments_but_keep_the_users_extras()
    {
        var p = new GameProfile { WinMode = "full", Res = "1920x1080", Hz = 144, Extra = "-foo" };
        Assert.Equal("-foo", GameLaunchOptions.BuildArgs(GameLaunchOptions.WithAutoStyle(p, "none")));
        Assert.Equal("-fullscreen -w 1920 -h 1080 -freq 144 -foo", GameLaunchOptions.BuildArgs(GameLaunchOptions.WithAutoStyle(p, "source")));
        var chosen = new GameProfile { WinMode = "full", Style = "unity", StyleChosen = true };
        Assert.Equal("-screen-fullscreen 1", GameLaunchOptions.BuildArgs(GameLaunchOptions.WithAutoStyle(chosen, "none"))); // the user's choice wins
    }
}
