// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Where Ilmenyx keeps its settings and caches: XDG folders on Linux, %APPDATA% and %LOCALAPPDATA% on Windows. The one place for that choice.</summary>
public static class IlmenyxPaths
{
    /// <summary>Replaces both folders for this process: tools that open the real window (tools/Ilmenyx.PadSim) must not touch the user's data. Windows has no variable that moves %APPDATA%.</summary>
    public static string? Override { get; set; }

    public static string ConfigFolder()
    {
        if (Override is { } o) return o;
        if (OperatingSystem.IsWindows()) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ilmenyx");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string cfg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c && Path.IsPathRooted(c) ? c : Path.Combine(home, ".config");
        return Path.Combine(cfg, "ilmenyx");
    }

    public static string CacheFolder()
    {
        if (Override is { } o) return Path.Combine(o, "cache");
        if (OperatingSystem.IsWindows()) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilmenyx", "cache");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } c && Path.IsPathRooted(c) ? c : Path.Combine(home, ".cache");
        return Path.Combine(cache, "ilmenyx");
    }
}
