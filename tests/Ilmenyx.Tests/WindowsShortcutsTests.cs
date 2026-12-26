// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class WindowsShortcutsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ilmenyx-lnk " + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint CommandLineToArgvW(string line, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    [Fact]
    public void ShortcutIsReadBackAsWritten()
    {
        if (!OperatingSystem.IsWindows()) return;
        string program = Environment.ProcessPath!, args = "\"C:\\pasta com espaço\\Ilmenyx.Desktop.dll\" --play \"Manual:C:\\Jogos\\Ação\\jogo.exe\"";
        var written = new ShortcutInfo(program, args, Path.GetDirectoryName(program)!, program, "Abre o jogo", WindowsShortcuts.Minimized);
        string path = WindowsShortcuts.Write(root, WindowsShortcuts.FileName(root, "Jogo: Ação?", args), written);
        Assert.Equal("Jogo Ação.lnk", Path.GetFileName(path));
        Assert.Equal(written, WindowsShortcuts.Read(path));
        // the same game replaces its file; another game of the same name gets its own
        Assert.Equal("Jogo Ação.lnk", WindowsShortcuts.FileName(root, "Jogo: Ação?", args));
        Assert.NotEqual("Jogo Ação.lnk", WindowsShortcuts.FileName(root, "Jogo: Ação?", "--play outro"));
    }

    [Fact]
    public void ArgumentsSurviveTheCommandLine()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] args = ["--play", "Steam:620", "Manual:C:\\a b\\jogo.exe", "com \"aspas\"", "fim\\", "com espaço\\", ""];
        nint list = CommandLineToArgvW("x " + string.Join(' ', args.Select(WindowsShortcuts.Quote)), out int count);
        try { Assert.Equal(args, Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, i * nint.Size))!)); }
        finally { LocalFree(list); }
    }

    [Theory]
    [InlineData("Half-Life 2", "Half-Life 2")] [InlineData("A/B\\C:D*E?F\"G<H>I|J", "A B C D E F G H I J")] [InlineData("fim... ", "fim")]
    [InlineData("CON", "_CON")] [InlineData("com1.exe", "_com1.exe")] [InlineData("Conquest", "Conquest")] [InlineData("???", "Ilmenyx")]
    public void GameNameBecomesAValidFileName(string name, string file) { if (OperatingSystem.IsWindows()) Assert.Equal(file, WindowsShortcuts.SafeName(name)); }
}
