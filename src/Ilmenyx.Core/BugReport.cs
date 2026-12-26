// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text;

namespace Ilmenyx.Core;

/// <summary>Basic, non-identifying facts a user may add to a problem report (all optional and editable before sending).</summary>
public sealed record BugInfo(string AppVersion, string PackageFormat, string? Distro, string? Desktop, string? Session);

/// <summary>
/// The "Relatar um problema" email: a mailto link with a template, plus the optional basic info. Nothing is sent by the app: the user's mail
/// program opens and the user sends it. Only version, package format, distro name/version, desktop and session type are collected; never
/// serial numbers, paths, user or host names (docs/arquitetura.md).
/// </summary>
public static class BugReport
{
    public const string Address = "ilmenyx.technology@gmail.com";
    public const int MaxUriLength = 6000;
    public const string WindowsFormat = "Windows";

    /// <param name="env">Environment variable reader.</param>
    /// <param name="readText">Reads a small text file; null when missing or unreadable.</param>
    public static BugInfo Collect(string appVersion, Func<string, string?> env, Func<string, string?> readText)
    {
        // In a Flatpak /etc/os-release describes the runtime; the host's is exposed under /run/host.
        bool flatpak = env("FLATPAK_ID") is { Length: > 0 } || readText("/.flatpak-info") is not null;
        string format = flatpak ? "Flatpak" : env("APPIMAGE") is { Length: > 0 } ? "AppImage" : "linux";
        string? distro = DistroName(flatpak ? readText("/run/host/os-release") ?? readText("/etc/os-release") : readText("/etc/os-release"));
        string? desktop = Clean(env("XDG_CURRENT_DESKTOP"));
        string? session = env("XDG_SESSION_TYPE")?.Trim().ToLowerInvariant() switch
        {
            "wayland" => "Wayland", "x11" => "X11",
            _ => env("WAYLAND_DISPLAY") is { Length: > 0 } ? "Wayland" : env("DISPLAY") is { Length: > 0 } ? "X11" : null,
        };
        return new(Clean(appVersion) ?? "?", format, distro, desktop, session);
    }

    /// <summary>"CachyOS Linux" or "Ubuntu 24.04" from os-release text; PRETTY_NAME wins, else NAME + VERSION_ID. Null when neither is there.</summary>
    public static string? DistroName(string? osRelease)
    {
        if (osRelease is null) return null;
        var kv = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in osRelease.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0 || line[0] == '#') continue;
            kv[line[..eq].Trim()] = line[(eq + 1)..].Trim().Trim('"', '\'');
        }
        if (Clean(kv.GetValueOrDefault("PRETTY_NAME")) is { } pretty) return pretty;
        return Clean(((kv.GetValueOrDefault("NAME") ?? "") + " " + (kv.GetValueOrDefault("VERSION_ID") ?? "")).Trim());
    }

    /// <summary>One line, no control characters, at most 80 characters; null when empty.</summary>
    private static string? Clean(string? s)
    {
        if (s is null) return null;
        var sb = new StringBuilder();
        foreach (char c in s) if (!char.IsControl(c)) sb.Append(c);
        string t = sb.ToString().Trim();
        return t.Length == 0 ? null : t.Length > 80 ? t[..80] : t;
    }

    /// <summary>The editable info block shown in the panel and added to the email body.</summary>
    public static string InfoText(BugInfo i)
    {
        var lines = new List<string> { L.T($"Versão do Ilmenyx Controller: {i.AppVersion}"), L.T($"Formato do pacote: {i.PackageFormat}") };
        if (i.Distro is not null) lines.Add(i.PackageFormat == WindowsFormat ? L.T($"Sistema: {i.Distro}") : L.T($"Distribuição: {i.Distro}"));
        if (i.Desktop is not null || i.Session is not null) lines.Add(L.T($"Desktop: {i.Desktop ?? "?"} · Sessão: {i.Session ?? "?"}"));
        return string.Join('\n', lines);
    }

    public static string Subject(string appVersion) => L.T($"Ilmenyx Controller {Clean(appVersion) ?? "?"} — relato de problema");

    /// <param name="info">The (possibly edited) info text; null or blank = the user left it out.</param>
    public static string Body(string? info)
    {
        string body = L.T("O que aconteceu:\n\n\nPassos para reproduzir:\n\n\nO que eu esperava:\n\n");
        return string.IsNullOrWhiteSpace(info) ? body : body + "\n" + L.T("--- Informações básicas (pode editar ou apagar) ---") + "\n" + info.Trim() + "\n";
    }

    /// <summary>mailto: link; subject and body are percent-encoded (spaces as %20, line breaks as %0D%0A). Null if the result is too long for a mail program.</summary>
    public static string? MailtoUri(string subject, string body)
    {
        string Esc(string s) => Uri.EscapeDataString(s.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        string uri = $"mailto:{Address}?subject={Esc(subject)}&body={Esc(body)}";
        return uri.Length > MaxUriLength ? null : uri;
    }

    /// <summary>The same text for "Copiar informações": address, subject and body, to paste into any mail program.</summary>
    public static string PlainText(string subject, string body) => $"{Address}\n{subject}\n\n{body}";
}
