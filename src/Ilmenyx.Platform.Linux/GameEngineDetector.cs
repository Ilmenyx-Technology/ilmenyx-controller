// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Platform.Linux;

/// <summary>An engine recognised from file names. <paramref name="Style"/> is the launch-argument style: "unreal", "unity", "source", or "none" (no known command-line format for resolution/window).</summary>
public sealed record GameEngine(string Name, string Style)
{
    public bool HasLaunchStyle => Style != "none";
}

/// <summary>
/// Guesses the engine of a game only from file and folder names next to the executable and a few levels up (no file content is read, links are not followed,
/// folder listings are capped), so it works before the first run. Null = unknown.
/// </summary>
public static class GameEngineDetector
{
    private const int MaxEntries = 2000, MaxLevels = 5;

    public static GameEngine? Detect(string? exe)
    {
        if (string.IsNullOrEmpty(exe)) return null;
        try
        {
            string? dir = Path.GetDirectoryName(exe);
            if (dir is null) return null;
            string name = Path.GetFileNameWithoutExtension(exe);
            if (exe.EndsWith("-Win64-Shipping.exe", StringComparison.OrdinalIgnoreCase) || exe.EndsWith("-Win32-Shipping.exe", StringComparison.OrdinalIgnoreCase)
                || exe.EndsWith("-Linux-Shipping", StringComparison.OrdinalIgnoreCase)) return new("Unreal", "unreal");
            if (IsFile(dir, "UnityPlayer.dll") || IsFile(dir, "UnityPlayer.so") || IsFile(dir, name + "_Data", "globalgamemanagers")) return new("Unity", "unity");
            if (IsFile(dir, "CrySystem.dll")) return new("CryEngine", "none");
            if (IsFile(dir, "data.win")) return new("GameMaker", "none");
            if (name.Length > 0 && IsFile(dir, name + ".pck")) return new("Godot", "none");
            if (IsDir(dir, "renpy")) return new("Ren'Py", "none");
            if (IsFile(dir, "META-INF", "AIR", "application.xml") || IsDir(dir, "Adobe AIR")) return new("Adobe AIR", "none"); // e.g. Brawlhalla (captive runtime)
            if (HasFile(dir, "Game.rgss?a") || HasFile(dir, "Game.rgssad") || IsFile(dir, "www", "js", "rpg_core.js") || IsFile(dir, "js", "rmmz_core.js") || IsFile(dir, "js", "rpg_core.js")) return new("RPG Maker", "none");
            for (int i = 0; i < MaxLevels && dir is not null; i++, dir = Path.GetDirectoryName(dir))
            {
                if (IsDir(dir, "Engine") && (IsDir(dir, "Engine", "Binaries") || IsDir(dir, "Engine", "Content"))) return new("Unreal", "unreal");
                if (HasFile(Path.Combine(dir, "Content", "Paks"), "*.pak")) return new("Unreal", "unreal");
                if (IsFile(dir, "gameinfo.gi") || IsDir(dir, "game", "bin", "win64") || IsDir(dir, "game", "bin", "linuxsteamrt64")) return new("Source 2", "source");
                if (IsFile(dir, "hl2.exe") || IsFile(dir, "hl2_linux") || IsFile(dir, "bin", "engine.dll") && HasGameInfoTxt(dir)) return new("Source", "source");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>Launch style for the engine ("unreal", "unity", "source", "none"), null when unknown.</summary>
    public static string? StyleFor(string? exe) => Detect(exe)?.Style;

    private static bool IsLink(FileSystemInfo i) => i.Exists && i.LinkTarget is not null;
    private static bool IsFile(params string[] parts) { var f = new FileInfo(Path.Combine(parts)); return f.Exists && !IsLink(f); }
    private static bool IsDir(params string[] parts) { var d = new DirectoryInfo(Path.Combine(parts)); return d.Exists && !IsLink(d); }

    /// <summary>Any file matching the pattern (looks at no more than MaxEntries names).</summary>
    private static bool HasFile(string dir, string pattern)
    {
        var d = new DirectoryInfo(dir);
        return d.Exists && !IsLink(d) && d.EnumerateFiles(pattern).Take(MaxEntries).Any(f => !IsLink(f));
    }

    private static bool HasGameInfoTxt(string dir)
    {
        if (IsFile(dir, "gameinfo.txt")) return true;
        return new DirectoryInfo(dir).EnumerateDirectories().Take(64).Any(d => !IsLink(d) && IsFile(d.FullName, "gameinfo.txt"));
    }
}
