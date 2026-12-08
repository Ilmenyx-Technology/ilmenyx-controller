// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Fixtures only: no mail program, no network, no real machine data.
using System.Text.Json;
using System.Text.RegularExpressions;
using Ilmenyx.Core;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class BugReportTests
{
    private const string OsRelease = "NAME=\"Ubuntu\"\nVERSION_ID=\"24.04\"\nPRETTY_NAME=\"Ubuntu 24.04.1 LTS\"\nHOME_URL=\"https://www.ubuntu.com/\"\n";

    private static Func<string, string?> Env(params (string, string)[] vars) => k => vars.Where(v => v.Item1 == k).Select(v => v.Item2).FirstOrDefault();
    private static Func<string, string?> Files(params (string, string)[] files) => k => files.Where(f => f.Item1 == k).Select(f => f.Item2).FirstOrDefault();

    [Fact]
    public void CollectsDistroDesktopAndSessionFromFixtures()
    {
        var i = BugReport.Collect("0.35.0", Env(("XDG_CURRENT_DESKTOP", "KDE"), ("XDG_SESSION_TYPE", "wayland")), Files(("/etc/os-release", OsRelease)));
        Assert.Equal(new BugInfo("0.35.0", "linux", "Ubuntu 24.04.1 LTS", "KDE", "Wayland"), i);
        Assert.Equal("Versão do Ilmenyx Controller: 0.35.0\nFormato do pacote: linux\nDistribuição: Ubuntu 24.04.1 LTS\nDesktop: KDE · Sessão: Wayland", BugReport.InfoText(i));
    }

    [Fact]
    public void PackageFormatAndHostDistroInsideAFlatpak()
    {
        var flat = BugReport.Collect("1", Env(("FLATPAK_ID", "io.github.x"), ("DISPLAY", ":0")), Files(("/run/host/os-release", "NAME=Fedora Linux\nVERSION_ID=41\n"), ("/etc/os-release", "PRETTY_NAME=\"Freedesktop SDK\"\n")));
        Assert.Equal("Flatpak", flat.PackageFormat); Assert.Equal("Fedora Linux 41", flat.Distro); Assert.Equal("X11", flat.Session);
        Assert.Equal("AppImage", BugReport.Collect("1", Env(("APPIMAGE", "/tmp/x.AppImage")), Files()).PackageFormat);
        var none = BugReport.Collect("1", Env(), Files());
        Assert.Null(none.Distro); Assert.Null(none.Desktop); Assert.Null(none.Session);
        Assert.DoesNotContain("Distribuição", BugReport.InfoText(none));
    }

    [Fact]
    public void InfoNeverCarriesPathsUsersOrControlCharacters()
    {
        var i = BugReport.Collect("0.35.0", Env(("XDG_CURRENT_DESKTOP", "KDE\nHOME=/home/maria"), ("HOME", "/home/maria"), ("USER", "maria")), Files(("/etc/os-release", "PRETTY_NAME=\"Arch\"\nHOSTNAME=pc-da-maria\n")));
        string all = BugReport.InfoText(i) + BugReport.Body(BugReport.InfoText(i));
        Assert.DoesNotContain('\r', i.Desktop!); Assert.DoesNotContain('\n', i.Desktop!);
        Assert.DoesNotContain("pc-da-maria", all); Assert.DoesNotContain("maria", all.Replace("HOME=/home/maria", "")); // only what the desktop line itself said, flattened
    }

    [Fact]
    public void MailtoEscapesAndKeepsTheFixedAddress()
    {
        string subject = BugReport.Subject("0.35.0");
        Assert.Equal("Ilmenyx Controller 0.35.0 — relato de problema", subject);
        string body = "linha 1 & x=y?\n#fim 100% é \"ok\"";
        string uri = BugReport.MailtoUri(subject, body)!;
        Assert.StartsWith("mailto:ilmenyx.technology@gmail.com?subject=Ilmenyx%20Controller%200.35.0%20%E2%80%94%20relato%20de%20problema&body=", uri);
        string encoded = uri[(uri.IndexOf("&body=", StringComparison.Ordinal) + 6)..];
        Assert.DoesNotContain(' ', encoded); Assert.DoesNotContain('&', encoded); Assert.DoesNotContain('#', encoded); Assert.DoesNotContain('?', encoded); Assert.DoesNotContain('\n', encoded);
        Assert.Equal(body.Replace("\n", "\r\n"), Uri.UnescapeDataString(encoded)); // line breaks as CRLF, everything else round-trips
        Assert.Equal(1, uri.Count(c => c == '?')); Assert.Single(Regex.Matches(uri, "&body="));
    }

    [Fact]
    public void BodyHasTheTemplateAndTheInfoOnlyWhenKept()
    {
        string withInfo = BugReport.Body("Versão: 1");
        Assert.Contains("O que aconteceu:", withInfo); Assert.Contains("Passos para reproduzir:", withInfo); Assert.Contains("O que eu esperava:", withInfo); Assert.Contains("Versão: 1", withInfo);
        string without = BugReport.Body(null);
        Assert.DoesNotContain("Informações básicas", without); Assert.Equal(without, BugReport.Body("  \n "));
    }

    [Fact]
    public void TooLongMailtoIsRefusedInsteadOfCut() => Assert.Null(BugReport.MailtoUri("s", new string('x', 7000)));

    // ---- no testing-status notices in the interface texts (they live in Sem_teste.md and behind the Bug button) ----
    private static readonly Regex TestingNotice = new(
        @"n[ãa]o\s+testad|not\s+tested|untested|no\s+(se\s+)?prob(ad|ó)|sin\s+probar|a[úu]n\s+no\s+se\s+prob|todav[íi]a\s+no\s+se\s+prob|hardware\s+real|real\s+hardware|hardware\s+verdadero|ainda\s+n[ãa]o\s+foram\s+testad|testes\s+n[ãa]o\s+realizad|NÃO\s+TESTAD",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Theory, MemberData(nameof(HelpLanguages))]
    public void HelpCenterAndTourHaveNoTestingStatusNotices(string language)
    {
        var t = HelpContent.For(language);
        var texts = t.Ui.Values.Concat(t.Groups.Select(g => g.Title)).Concat(t.Tour.SelectMany(s => s.Highlights.Append(s.Title).Append(s.Body)))
            .Concat(t.Sections.SelectMany(s => new[] { s.Title, s.Purpose }.Concat(s.Steps).Concat(s.Faq.SelectMany(f => new[] { f.Question, f.Answer }))));
        Assert.All(texts, x => Assert.DoesNotMatch(TestingNotice, x));
    }

    public static TheoryData<string> HelpLanguages() { var d = new TheoryData<string>(); foreach (var l in HelpContent.Languages) d.Add(l); return d; }

    [Theory, InlineData("en"), InlineData("es")]
    public void LocaleCatalogsHaveNoTestingStatusNotices(string code)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ilmenyx.slnx"))) dir = dir.Parent;
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir!.FullName, "src", "Ilmenyx.Core", "Locales", code + ".json")))!;
        // The doctor's one-line scope statement (CLI, matched by the package scripts) is not a hardware-testing notice.
        Assert.All(map.Where(kv => !kv.Key.StartsWith("GUI nao testada", StringComparison.Ordinal)), kv => { Assert.DoesNotMatch(TestingNotice, kv.Key); Assert.DoesNotMatch(TestingNotice, kv.Value); });
    }
}
