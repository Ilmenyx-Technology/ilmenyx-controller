// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>
/// Starts a game on Windows and follows it until it closes. No power plan, GameMode, MangoHud or Proton here: those are Linux-only.
/// The game is found by its executable path under the install folder; cancelling stops the waiting and never kills the game.
/// </summary>
public sealed class WindowsGameLauncher
{
    private static readonly string[] AllowedSchemes = ["steam://", "com.epicgames.launcher://"];
    /// <summary>Polls of 1.5 s while waiting for the process to appear (about 90 s).</summary>
    public int StartPolls { get; init; } = 60;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(1500);
    /// <summary>Process paths of the running processes; replaceable for fixtures.</summary>
    public Func<IReadOnlyList<string>> RunningPaths { get; init; } = ProcessPaths;
    /// <summary>Starts what the game needs (program, arguments, working folder) or opens an address with the shell; replaceable for fixtures.</summary>
    public Action<ProcessStartInfo> Start { get; init; } = psi => { using var p = Process.Start(psi); };

    public async Task<FpsSession?> RunAsync(LibGame g, GameProfile p, string gpuVendor, Action<string> status, Action<string> learnedExe, CancellationToken ct)
    {
        string? exe = p.ExePath ?? g.ExePath;
        status(L.T($"Iniciando {g.Name}…"));
        try
        {
            if (g.IsSteam) Start(Shell($"steam://rungameid/{g.Id}"));
            else if (g.LaunchUri is { } uri && AllowedSchemes.Any(s => uri.StartsWith(s, StringComparison.OrdinalIgnoreCase))) Start(Shell(uri));
            else if (exe is not null && WindowsGameLibrary.IsProgram(exe))
            {
                // Riot games open through the client, which is not the game's own program: its arguments come from the library entry.
                string args = string.Join(' ', new[] { g.Args, p.Extra }.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()));
                Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
            }
            else throw new InvalidOperationException(L.T("Não achei o executável deste jogo. Escolha o arquivo na seção Desempenho."));
        }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException(L.T("Não foi possível iniciar ") + g.Name + ": " + e.Message, e); }

        string folder = g.InstallDir is { Length: > 0 } d ? d : Path.GetDirectoryName(exe) ?? "";
        if (folder.Length == 0) { status(L.T($"Não detectei o processo do jogo (ele pode ter demorado a abrir). Os ajustes continuam aplicados.")); return null; }
        bool Running() => Under(RunningPaths(), folder);
        bool found = false;
        for (int i = 0; i < StartPolls && !(found = Running()); i++) await Task.Delay(PollInterval, ct);
        if (!found) { status(L.T("Não detectei o processo do jogo (ele pode ter demorado a abrir). Os ajustes continuam aplicados.")); return null; }
        status(L.T($"{g.Name} em execução") + ".");
        int quiet = 0;
        while (quiet < 6) { await Task.Delay(PollInterval, ct); quiet = Running() ? 0 : quiet + 1; }
        status(L.T($"{g.Name} encerrado. Ajustes temporários desfeitos."));
        return null;
    }

    /// <summary>True while a process runs from the game's folder (the install folder, else the executable's). Replaceable list of paths for fixtures.</summary>
    public static bool IsRunning(LibGame g, string? exe, Func<IReadOnlyList<string>>? paths = null)
    {
        string folder = g.InstallDir is { Length: > 0 } d ? d : exe is null ? "" : Path.GetDirectoryName(exe) ?? "";
        return folder.Length > 0 && Under((paths ?? ProcessPaths)(), folder);
    }

    private static ProcessStartInfo Shell(string address) => new(address) { UseShellExecute = true };

    /// <summary>True when one of the paths is a file inside <paramref name="folder"/>.</summary>
    public static bool Under(IEnumerable<string> paths, string folder)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return paths.Any(p => p.StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> ProcessPaths()
    {
        var list = new List<string>();
        foreach (var proc in Process.GetProcesses())
            using (proc)
                try { if (proc.MainModule?.FileName is { Length: > 0 } f) list.Add(f); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { } // other users' / protected processes
        return list;
    }
}
