// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class AutoStyleTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ilmenyx-style-").FullName;
    public void Dispose() => Directory.Delete(root, true);
    private string Make(string exeRelative, params string[] extra)
    {
        string exe = Path.Combine(root, exeRelative); Directory.CreateDirectory(Path.GetDirectoryName(exe)!); File.WriteAllText(exe, "");
        foreach (var e in extra) { string f = Path.Combine(root, e); if (e.EndsWith('/')) Directory.CreateDirectory(f); else { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, ""); } }
        return exe;
    }

    [Fact]
    public void Engine_is_guessed_from_the_files_next_to_the_exe()
    {
        Assert.Equal("unreal", GameEngineDetector.StyleFor(Make("a/Game/Binaries/Win64/Foo-Win64-Shipping.exe")));
        Assert.Equal("unreal", GameEngineDetector.StyleFor(Make("b/Game/Binaries/Win64/Foo.exe", "b/Engine/Binaries/")));
        Assert.Equal("unity", GameEngineDetector.StyleFor(Make("c/Foo.exe", "c/UnityPlayer.dll")));
        Assert.Equal("unity", GameEngineDetector.StyleFor(Make("d/Foo.exe", "d/Foo_Data/globalgamemanagers")));
        Assert.Null(GameEngineDetector.StyleFor(Make("e/Foo.exe", "e/Engine/")));  // an empty "Engine" folder alone proves nothing
        Assert.Null(GameEngineDetector.StyleFor(Make("f/Foo.exe")));
        Assert.Null(GameEngineDetector.StyleFor(null));
    }

    [Fact]
    public void An_explicit_choice_wins_and_the_default_follows_the_guess()
    {
        var auto = new GameProfile { WinMode = "full" };
        Assert.Equal("-screen-fullscreen 1", GameLaunchOptions.BuildArgs(GameLaunchOptions.WithAutoStyle(auto, "unity")));
        Assert.Equal("unity", GameLaunchOptions.WithAutoStyle(auto, "unity").Style);
        Assert.Same(auto, GameLaunchOptions.WithAutoStyle(auto, null));
        Assert.Same(auto, GameLaunchOptions.WithAutoStyle(auto, "source"));
        var chosenSource = new GameProfile { WinMode = "borderless", StyleChosen = true };
        Assert.Equal("source", GameLaunchOptions.WithAutoStyle(chosenSource, "unreal").Style);
        var oldUnity = new GameProfile { Style = "unity" }; // saved before the flag existed
        Assert.Equal("unity", GameLaunchOptions.WithAutoStyle(oldUnity, "unreal").Style);
        Assert.Equal("unreal", GameLaunchOptions.StyleOfEngine("Unreal")); Assert.Null(GameLaunchOptions.StyleOfEngine(null));
        Assert.Equal("-popupwindow", GameLaunchOptions.BuildArgs(GameLaunchOptions.WithAutoStyle(new GameProfile { WinMode = "borderless" }, "unity")));
    }
}
