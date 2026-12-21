// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Steam's library folders and app manifests: the same files on Linux and Windows. Read-only.</summary>
public static class SteamLibraryFiles
{
    private static readonly string[] IgnoredPrefixes = ["Proton", "Steam Linux Runtime", "Steamworks Common", "SteamVR"];

    public static IReadOnlyList<string> LibraryFolders(string steam)
    {
        var list = new List<string> { steam };
        try
        {
            string f = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(f) && new FileInfo(f).Length < 1 << 20)
                foreach (var (_, c) in Vdf.Parse(File.ReadAllText(f)).Child("libraryfolders")?.Children ?? [])
                    if (c.Get("path") is { Length: > 0 } p && Path.IsPathRooted(p) && Directory.Exists(p) && !list.Contains(p, StringComparer.Ordinal)) list.Add(p);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>Installed games of every Steam library under <paramref name="steamRoots"/>.</summary>
    public static IEnumerable<LibGame> Games(IEnumerable<string> steamRoots)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var steam in steamRoots)
            foreach (var lib in LibraryFolders(steam))
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                IEnumerable<string> files; try { files = Directory.EnumerateFiles(apps, "appmanifest_*.acf").OrderBy(f => f, StringComparer.Ordinal).Take(2048).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var acf in files)
                    if (ParseManifest(acf, apps) is { } g && seen.Add(g.Id)) yield return g;
            }
    }

    public static LibGame? ParseManifest(string acf, string steamapps)
    {
        try
        {
            if (new FileInfo(acf).Length > 1 << 20) return null;
            var st = Vdf.Parse(File.ReadAllText(acf)).Child("AppState");
            string? id = st?.Get("appid"), name = st?.Get("name"), dir = st?.Get("installdir");
            if (id is null || name is null || dir is null || id.Length > 12 || !id.All(char.IsAsciiDigit)) return null;
            if (long.TryParse(st!.Get("StateFlags"), out long flags) && (flags & 4) == 0) return null; // 4 = fully installed
            if (id == "228980" || IgnoredPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return null;
            string full = Path.GetFullPath(Path.Combine(steamapps, "common", dir));
            if (!full.StartsWith(Path.GetFullPath(Path.Combine(steamapps, "common")) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !Directory.Exists(full)) return null;
            return new LibGame("Steam", id, name, full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
