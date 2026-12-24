// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text;
using Ilmenyx.Core;
using Microsoft.Win32;

namespace Ilmenyx.Platform.Windows;

/// <summary>Where Unity keeps PlayerPrefs on Windows (HKCU); replaceable so tests use a dictionary.</summary>
public interface IPrefsRegistry
{
    /// <summary>DWORD values of HKCU\<paramref name="subKey"/> (empty when the key does not exist).</summary>
    IReadOnlyDictionary<string, int> Dwords(string subKey);
    bool SetDword(string subKey, string name, int value);
}

public sealed class WindowsPrefsRegistry : IPrefsRegistry
{
    public IReadOnlyDictionary<string, int> Dwords(string subKey)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!OperatingSystem.IsWindows()) return d;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(subKey);
            foreach (var n in (k?.GetValueNames() ?? []).Take(2048))
                if (k!.GetValueKind(n) == RegistryValueKind.DWord && k.GetValue(n) is int v) d[n] = v;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return d;
    }

    public bool SetDword(string subKey, string name, int value)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { using var k = Registry.CurrentUser.OpenSubKey(subKey, writable: true); if (k is null) return false; k.SetValue(name, value, RegistryValueKind.DWord); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return false; }
    }
}

/// <param name="Done">The engine's own setting now says "fullscreen window" (it already did, or it was changed).</param>
/// <param name="Undo">What to write back to restore the old values exactly; keep it in the profile (empty when nothing was changed).</param>
public sealed record BorderlessResult(bool Done, IReadOnlyList<string> Undo, string Message);

/// <summary>
/// "Fullscreen window" (borderless) for games whose engine keeps the mode in a file Ilmenyx can read: Unity (PlayerPrefs in the registry) and
/// Unreal (GameUserSettings.ini). Only values that already exist are changed, the old ones are returned so they can be put back exactly,
/// and no key or file is ever deleted. Games rewrite these settings, so this runs right before each launch.
/// </summary>
public static class BorderlessMode
{
    private const string UnityPrefix = "Screenmanager Fullscreen mode", OldUnityPrefix = "Screenmanager Is Fullscreen mode", UnrealSection = "[/Script/Engine.GameUserSettings]";

    public static BorderlessResult Apply(string? engine, string? exe, IPrefsRegistry registry, string? localAppData = null)
    {
        if (exe is null) return Fail();
        return engine switch
        {
            "Unity" => Unity(exe, registry),
            "Unreal" => Unreal(exe, localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            _ => Fail(),
        };
    }

    private static BorderlessResult Fail() => new(false, [], L.T("Este jogo não deixa o Ilmenyx mudar o modo de tela: escolha \"Janela sem bordas\" no menu de vídeo do jogo."));
    private static BorderlessResult OpenOnce() => new(false, [], L.T("Abra o jogo uma vez para ele gravar as opções de vídeo e tente de novo."));
    private static BorderlessResult Ok(List<string> undo) => new(true, undo, L.T("Tela cheia sem borda garantida para este jogo."));

    // ---- Unity ----
    private static BorderlessResult Unity(string exe, IPrefsRegistry registry)
    {
        string? info = null;
        try { info = Path.Combine(Path.GetDirectoryName(exe) ?? "", Path.GetFileNameWithoutExtension(exe) + "_Data", "app.info"); if (!File.Exists(info) || new FileInfo(info).Length > 4096) return Fail(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return Fail(); }
        string[] lines;
        try { lines = File.ReadAllLines(info).Select(l => l.Trim()).ToArray(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Fail(); }
        if (lines.Length < 2 || lines[0].Length == 0 || lines[1].Length == 0 || lines[0].Contains('\\') || lines[1].Contains('\\')) return Fail();
        string sub = @"Software\" + lines[0] + @"\" + lines[1];
        var all = registry.Dwords(sub);
        var found = all.Where(kv => kv.Key.StartsWith(UnityPrefix, StringComparison.Ordinal)).ToList();
        // Before Unity 2018 only "fullscreen: yes/no" is stored (Cuphead); with Direct3D 11 "yes" is a borderless window unless the game was built otherwise.
        bool oldUnity = found.Count == 0;
        if (oldUnity) found = all.Where(kv => kv.Key.StartsWith(OldUnityPrefix, StringComparison.Ordinal)).ToList();
        if (found.Count == 0) return OpenOnce();
        var undo = new List<string>();
        foreach (var (name, old) in found)
        {
            if (old == 1) continue;
            if (!registry.SetDword(sub, name, 1)) return new(false, undo, L.T("Não consegui gravar a opção de vídeo do jogo."));
            undo.Add($"reg\t{sub}\t{name}\t{old}");
        }
        return oldUnity ? new(true, undo, L.T("Tela cheia ligada para este jogo. Ele só guarda ligada ou desligada, e normalmente ela já é sem borda.")) : Ok(undo);
    }

    // ---- Unreal ----
    private static BorderlessResult Unreal(string exe, string localAppData)
    {
        string stem = Path.GetFileNameWithoutExtension(exe);
        foreach (var suffix in new[] { "-Win64-Shipping", "-Win32-Shipping" }) if (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) stem = stem[..^suffix.Length];
        var names = new List<string> { stem };
        string? dir = Path.GetDirectoryName(exe); // <Project>\Binaries\Win64
        if (dir is not null && Path.GetDirectoryName(Path.GetDirectoryName(dir)) is { } project && Path.GetFileName(project) is { Length: > 0 } pn) names.Add(pn);
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var platform in new[] { "WindowsNoEditor", "WindowsClient", "Windows" })
            {
                string ini = Path.Combine(localAppData, name, "Saved", "Config", platform, "GameUserSettings.ini");
                if (File.Exists(ini)) return EditIni(ini);
            }
        return OpenOnce();
    }

    private static BorderlessResult EditIni(string path)
    {
        try
        {
            if (new FileInfo(path) is not { LinkTarget: null, Length: > 0 and <= 4 << 20 }) return Fail();
            string text; Encoding enc;
            using (var r = new StreamReader(path, Encoding.UTF8, true)) { text = r.ReadToEnd(); enc = r.CurrentEncoding; }
            var lines = text.Split('\n'); var undo = new List<string>(); bool inSection = false, seen = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith('[')) { inSection = t.Equals(UnrealSection, StringComparison.OrdinalIgnoreCase); continue; }
                if (!inSection) continue;
                foreach (var key in new[] { "FullscreenMode", "LastConfirmedFullscreenMode" })
                {
                    if (!t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                    seen = true; string old = t[(key.Length + 1)..].Trim();
                    if (old == "1") break;
                    undo.Add($"ini\t{path}\t{key}\t{old}");
                    lines[i] = key + "=1" + (lines[i].EndsWith('\r') ? "\r" : "");
                    break;
                }
            }
            if (!seen) return OpenOnce();
            if (undo.Count > 0) Write(path, string.Join('\n', lines), enc);
            return Ok(undo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(false, [], L.T("Não consegui gravar a opção de vídeo do jogo.")); }
    }

    /// <summary>Atomic write: a copy of the original is kept once as ".ilmenyx-bak", the new text goes to a temporary file that replaces the original.</summary>
    private static void Write(string path, string text, Encoding enc)
    {
        string bak = path + ".ilmenyx-bak", tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        if (!File.Exists(bak)) File.Copy(path, bak);
        try { File.WriteAllText(tmp, text, enc); File.Move(tmp, path, overwrite: true); }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } }
    }

    /// <summary>Puts back the values <see cref="Apply"/> recorded. Entries that do not parse, or whose key or file is gone, are skipped (nothing is created or deleted).</summary>
    public static void Restore(IEnumerable<string> undo, IPrefsRegistry registry)
    {
        foreach (var entry in undo)
        {
            var f = entry.Split('\t');
            if (f.Length != 4) continue;
            try
            {
                if (f[0] == "reg" && int.TryParse(f[3], out int v)) registry.SetDword(f[1], f[2], v);
                else if (f[0] == "ini" && File.Exists(f[1]) && f[2] is "FullscreenMode" or "LastConfirmedFullscreenMode") RestoreIni(f[1], f[2], f[3]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void RestoreIni(string path, string key, string value)
    {
        string text; Encoding enc;
        using (var r = new StreamReader(path, Encoding.UTF8, true)) { text = r.ReadToEnd(); enc = r.CurrentEncoding; }
        var lines = text.Split('\n'); bool inSection = false, changed = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (t.StartsWith('[')) { inSection = t.Equals(UnrealSection, StringComparison.OrdinalIgnoreCase); continue; }
            if (inSection && t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) { lines[i] = key + "=" + value + (lines[i].EndsWith('\r') ? "\r" : ""); changed = true; break; }
        }
        if (changed) Write(path, string.Join('\n', lines), enc);
    }
}
