// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;
using System.Text.RegularExpressions;
using Ilmenyx.Core;
using Microsoft.Win32;

namespace Ilmenyx.Platform.Windows;

/// <summary>A GOG Galaxy game as the registry lists it (HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\id).</summary>
public sealed record GogEntry(string Id, string Name, string Path, string? Exe);

/// <summary>
/// Installed games on Windows: Steam, Epic, GOG, Riot and the executables the user added. Read-only; every source takes its roots as
/// parameters (the registry readers can be replaced), so tests use temporary folders.
/// </summary>
public sealed partial class WindowsGameLibrary(Func<IReadOnlyList<string>>? steamRoots = null, string? programData = null, Func<IReadOnlyList<GogEntry>>? gog = null) : IGameLibrary
{
    /// <summary>Kinds start with this word, which is what the "Windows" filter chip matches.</summary>
    public const string KindPrefix = "Windows · ";
    private readonly string programData = programData ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public IReadOnlyList<string> SteamRoots() => (steamRoots ?? RegistrySteamRoots)().Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<string> RegistrySteamRoots()
    {
        var list = new List<string>();
        if (!OperatingSystem.IsWindows()) return list;
        foreach (var (hive, key, value) in new[] { (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"), (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") })
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(value) as string is { Length: > 0 } p) list.Add(Path.GetFullPath(p)); // SteamPath uses forward slashes
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return list;
    }

    public static IReadOnlyList<GogEntry> RegistryGog()
    {
        var list = new List<GogEntry>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var games = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            foreach (var id in (games?.GetSubKeyNames() ?? []).Take(2048))
            {
                using var k = games!.OpenSubKey(id);
                if (k?.GetValue("gameName") as string is { Length: > 0 } name && k.GetValue("path") as string is { Length: > 0 } path)
                    list.Add(new GogEntry(id, name, path, k.GetValue("exe") as string));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return list;
    }

    public IEnumerable<LibGame> Steam() => SteamLibraryFiles.Games(SteamRoots()).Select(g => g with { Kind = KindPrefix + "Steam" });

    /// <summary>Epic Games Launcher manifests (*.item). Games with a missing install folder are left out.</summary>
    public static IEnumerable<LibGame> Epic(string manifests)
    {
        if (!Directory.Exists(manifests)) yield break;
        List<string> files; try { files = Directory.EnumerateFiles(manifests, "*.item").OrderBy(f => f, StringComparer.Ordinal).Take(2048).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files)
            if (ParseEpic(f) is { } g) yield return g;
    }

    public static LibGame? ParseEpic(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 1 << 20) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            string? S(string k) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? name = S("DisplayName"), dir = S("InstallLocation"), exe = S("LaunchExecutable"), app = S("AppName"), ns = S("CatalogNamespace"), item = S("CatalogItemId");
            if (name is null || dir is null || app is null || !Path.IsPathRooted(dir) || !Directory.Exists(dir)) return null;
            if (doc.RootElement.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;
            string? exePath = exe is { Length: > 0 } && !Path.IsPathRooted(exe) && Path.GetFullPath(Path.Combine(dir, exe)) is var full && full.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) ? full : null;
            string? uri = ns is { Length: > 0 } && item is { Length: > 0 } ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true" : null;
            return new LibGame("Epic", app, name, dir, exePath, uri, "", KindPrefix + "Epic Games");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static IEnumerable<LibGame> Gog(IEnumerable<GogEntry> entries)
    {
        foreach (var e in entries)
        {
            if (!Path.IsPathRooted(e.Path) || !Directory.Exists(e.Path)) continue;
            string? exe = e.Exe is { Length: > 0 } && Path.IsPathRooted(e.Exe) && File.Exists(e.Exe) ? e.Exe : null;
            yield return new LibGame("GOG", e.Id, e.Name, e.Path, exe, null, "", KindPrefix + "GOG");
        }
    }

    public static string RiotName(string product) => product switch
    {
        "league_of_legends" => "League of Legends", "valorant" => "VALORANT", "lion" => "2XKO", "bacon" => "Legends of Runeterra", _ => product,
    };

    [GeneratedRegex("""^\s*product_install_full_path:\s*"?([^"\r\n]+?)"?\s*$""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex InstallPathLine();

    /// <summary>Riot Client products that are installed: the yaml of each one in Metadata names the install folder; games open through RiotClientServices.exe.</summary>
    public static IEnumerable<LibGame> Riot(string riotData)
    {
        string? client = null;
        try
        {
            string installs = Path.Combine(riotData, "RiotClientInstalls.json");
            if (File.Exists(installs) && new FileInfo(installs).Length < 1 << 20)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(installs));
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("rc_default", out var rc) && rc.ValueKind == JsonValueKind.String) client = rc.GetString();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        string meta = Path.Combine(riotData, "Metadata");
        if (client is null || !Path.IsPathRooted(client) || !File.Exists(client) || !Directory.Exists(meta)) yield break;
        List<string> dirs; try { dirs = Directory.EnumerateDirectories(meta).OrderBy(d => d, StringComparer.Ordinal).Take(64).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var dir in dirs)
        {
            string id = Path.GetFileName(dir); // product.patchline, e.g. valorant.live
            int dot = id.IndexOf('.');
            if (dot <= 0 || dot == id.Length - 1) continue;
            string product = id[..dot], patchline = id[(dot + 1)..];
            string yaml = Path.Combine(dir, id + ".product_settings.yaml");
            string? install = null;
            try { if (File.Exists(yaml) && new FileInfo(yaml).Length < 1 << 20 && InstallPathLine().Match(File.ReadAllText(yaml)) is { Success: true } m) install = m.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (install is null || !Path.IsPathRooted(install) || !Directory.Exists(install)) continue;
            // Product and patchline go to a process command line: only plain identifiers.
            if (!Regex.IsMatch(product, "^[a-z0-9_]{1,32}$") || !Regex.IsMatch(patchline, "^[a-z0-9_]{1,32}$")) continue;
            yield return new LibGame("Riot", id, RiotName(product), install, client, null, $"--launch-product={product} --launch-patchline={patchline}", KindPrefix + "Riot Games");
        }
    }

    public Task<IReadOnlyList<LibGame>> ScanAsync(IEnumerable<CustomGame> custom, CancellationToken ct = default) => Task.Run<IReadOnlyList<LibGame>>(() =>
    {
        var all = new List<LibGame>();
        void Add(Func<IEnumerable<LibGame>> source) { try { all.AddRange(source()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { } }
        Add(Steam);
        Add(() => Epic(Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests")));
        Add(() => Gog((gog ?? RegistryGog)()));
        Add(() => Riot(Path.Combine(programData, "Riot Games")));
        foreach (var c in custom)
            if (IsProgram(c.Exe)) all.Add(new("Manual", c.Exe, string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(c.Exe) : c.Name, Path.GetDirectoryName(c.Exe) ?? "", c.Exe, null, c.Args, "Windows"));
        return all.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }, ct);

    /// <summary>"program arguments" as typed on Windows (no backslash escapes): the program in quotes, or unquoted up to ".exe". Null when it is not a program.</summary>
    public static HelperProgram? ParseHelperLine(string line)
    {
        var m = HelperLine().Match(line.Trim());
        string path = m.Groups["p"].Value;
        return m.Success && IsProgram(path) ? new HelperProgram { Path = path, Args = m.Groups["a"].Value.Trim() } : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:""(?<p>[^""]*)""|(?<p>.+?\.exe))(?:\s+(?<a>.*))?\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex HelperLine();

    public static bool IsProgram(string path)
    {
        try { return Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
