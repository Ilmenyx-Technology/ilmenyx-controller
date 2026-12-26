// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>
/// Starts a game on Windows and follows it until it closes, in high performance meanwhile if the profile asks, counting its frames when Windows allows. No GameMode, MangoHud or Proton here: those are Linux-only.
/// The game is found by its executable path under the install folder; cancelling stops the waiting and never kills the game.
/// </summary>
public sealed class WindowsGameLauncher
{
    private static readonly string[] AllowedSchemes = ["steam://", "com.epicgames.launcher://"];
    /// <summary>Polls of 1.5 s while waiting for the process to appear (about 90 s).</summary>
    public int StartPolls { get; init; } = 60;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(1500);
    /// <summary>The running processes; replaceable for fixtures.</summary>
    public Func<IReadOnlyList<(int Id, string Path)>> RunningProcesses { get; init; } = Processes;
    /// <summary>Starts counting the game's frames (<see cref="WindowsFps.Start"/>), or null when Windows does not allow it. Off unless the app sets it.</summary>
    public Func<FrameCounter, IDisposable?> MeasureFrames { get; init; } = _ => null;
    /// <summary>Starts what the game needs (program, arguments, working folder) or opens an address with the shell; replaceable for fixtures.</summary>
    public Func<ProcessStartInfo, Process?> Start { get; init; } = Process.Start;
    public WindowsPowerPlan PowerPlan { get; init; } = WindowsPowerPlan.Shared;

    public async Task<FpsSession?> RunAsync(LibGame g, GameProfile p, string gpuVendor, Action<string> status, Action<string> learnedExe, CancellationToken ct)
    {
        string? exe = p.ExePath ?? g.ExePath;
        var helpers = new List<(Process Proc, bool Close)>(); var helperPaths = new List<string>();
        IDisposable? power = null;
        try
        {
            if (p.HighPerfPlan && (power = PowerPlan.Raise()) is null) status(L.T("Não consegui ativar o perfil Alto desempenho."));
            bool any = false;
            foreach (var h in p.Helpers.Where(h => WindowsGameLibrary.IsProgram(h.Path)))
            {
                status(L.T($"Abrindo {Path.GetFileName(h.Path)}…"));
                try
                {
                    var proc = StartProgram(h.Path, h.Args);
                    any = true;
                    if (!string.Equals(h.Path, exe, StringComparison.OrdinalIgnoreCase)) helperPaths.Add(h.Path);
                    if (proc is not null) helpers.Add((proc, h.CloseWithGame));
                }
                catch (System.ComponentModel.Win32Exception e) { status(L.T("Não consegui abrir ") + h.Path + ": " + e.Message); }
            }
            if (any) await Task.Delay(PollInterval, ct);

            status(L.T($"Iniciando {g.Name}…"));
            try
            {
                if (g.IsSteam) Start(Shell($"steam://rungameid/{g.Id}"))?.Dispose();
                else if (g.LaunchUri is { } uri && AllowedSchemes.Any(s => uri.StartsWith(s, StringComparison.OrdinalIgnoreCase))) Start(Shell(uri))?.Dispose();
                else if (exe is not null && WindowsGameLibrary.IsProgram(exe))
                {
                    // Riot games open through the client, which is not the game: it gets no window or resolution arguments.
                    // The line stays a raw string: Windows paths would not survive SplitArguments' backslash escapes.
                    string graphics = g.Store == "Riot" ? p.Extra : GameLaunchOptions.BuildArgs(p); // BuildArgs already ends with Extra
                    StartProgram(exe, string.Join(' ', new[] { g.Args, graphics }.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())))?.Dispose();
                }
                else throw new InvalidOperationException(L.T("Não achei o executável deste jogo. Escolha o arquivo na seção Desempenho."));
            }
            catch (System.ComponentModel.Win32Exception e) { throw new IOException(L.T("Não foi possível iniciar ") + g.Name + ": " + e.Message, e); }

            // A helper that lives in the game's folder is not the game: it must not keep the session open.
            return await FollowAsync(g, exe, p, () => [.. RunningProcesses().Where(f => !helperPaths.Contains(f.Path, StringComparer.OrdinalIgnoreCase))], status, power is null ? "" : L.T(" · perfil Alto desempenho"), ct);
        }
        finally
        {
            power?.Dispose();
            foreach (var (proc, close) in helpers) await CloseHelperAsync(proc, close);
        }
    }

    private async Task<FpsSession?> FollowAsync(LibGame g, string? exe, GameProfile p, Func<IReadOnlyList<(int Id, string Path)>> processes, Action<string> status, string powerNote, CancellationToken ct)
    {
        string folder = FolderOf(g, exe);
        if (folder.Length == 0) { status(L.T($"Não detectei o processo do jogo (ele pode ter demorado a abrir). Os ajustes continuam aplicados.")); return null; }
        Task<List<int>> Running() => Task.Run(() => processes().Where(f => Under([f.Path], folder)).Select(f => f.Id).ToList(), ct);
        var pids = new List<int>();
        for (int i = 0; i < StartPolls && (pids = await Running()).Count == 0; i++) await Task.Delay(PollInterval, ct);
        if (pids.Count == 0) { status(L.T("Não detectei o processo do jogo (ele pode ter demorado a abrir). Os ajustes continuam aplicados.")); return null; }
        var frames = new FrameCounter(Stopwatch.Frequency); frames.Track(pids);
        var measuring = p.MeasureFps ? await Task.Run(() => MeasureFrames(frames), CancellationToken.None) : null;
        try
        {
            status(L.T($"{g.Name} em execução") + powerNote + (measuring is null ? "" : L.T(" · medindo o FPS")) + ".");
            int quiet = 0;
            while (quiet < 6) { await Task.Delay(PollInterval, ct); pids = await Running(); frames.Track(pids); quiet = pids.Count > 0 ? 0 : quiet + 1; }
        }
        finally { if (measuring is not null) await Task.Run(measuring.Dispose); } // ends the Windows session also when the following is cancelled
        if (measuring is null) { status(L.T($"{g.Name} encerrado. Ajustes temporários desfeitos.")); return null; }
        var session = await Task.Run(() => MangoHudPlay.ToSession(frames.Result(WindowsHardware.MainGpu(WindowsHardware.Gpus())?.Name), g.Name, DateTimeOffset.UtcNow, p.Res, p.GfxPreset, p.GfxUpscaling), ct);
        status(session is { } s
            ? L.T($"{g.Name} encerrado. Ajustes temporários desfeitos. Medido: {s.AvgFps:0} FPS típico (1% low {s.Low1Fps:0}) — salvo no desempenho medido do jogo.")
              + (s.CappedAt is { } cap ? L.T($" Limitado a {cap:0} FPS (vsync ou limite do jogo): o PC pode render mais. Para medir o máximo, desligue o vsync no jogo.") : "")
            : frames.TooManyLost ? L.T($"{g.Name} encerrado. Ajustes temporários desfeitos. Sessão não registrada: o Windows perdeu parte dos registros de quadros, e o número sairia errado.")
            : L.T($"{g.Name} encerrado. Ajustes temporários desfeitos. Sessão não registrada: menos de {MangoHudPlay.MinValidSeconds:0} s de jogo (os {MangoHudPlay.SkipStart:0} s iniciais e os {MangoHudPlay.SkipEnd:0} s finais não contam)."));
        return session;
    }

    private Process? StartProgram(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
        try { return Start(psi); }
        // The program is marked "run as administrator": only the shell can show Windows' own permission prompt, and the user answers it.
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == ElevationRequired) { psi.UseShellExecute = true; return Start(psi); }
    }

    /// <summary>Only for programs Ilmenyx itself started: asks the window to close, then ends the process after 1.5 s.</summary>
    private static async Task CloseHelperAsync(Process proc, bool close)
    {
        using (proc)
        {
            if (!close) return;
            try
            {
                if (proc.HasExited) return;
                proc.CloseMainWindow();
                using var limit = new CancellationTokenSource(1500);
                try { await proc.WaitForExitAsync(limit.Token); }
                catch (OperationCanceledException) { proc.Kill(); }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // already gone, or it runs as administrator
        }
    }

    /// <summary>True while a process runs from the game's folder (the install folder, else the executable's). Replaceable list of paths for fixtures.</summary>
    public static bool IsRunning(LibGame g, string? exe, Func<IReadOnlyList<string>>? paths = null)
    {
        string folder = FolderOf(g, exe);
        return folder.Length > 0 && Under((paths ?? ProcessPaths)(), folder);
    }

    private static string FolderOf(LibGame g, string? exe) => g.InstallDir is { Length: > 0 } d ? d : exe is null ? "" : Path.GetDirectoryName(exe) ?? "";

    /// <summary>The processes running from the game's folder right now.</summary>
    public static IReadOnlyList<int> FindPids(LibGame g, string? exe) =>
        FolderOf(g, exe) is { Length: > 0 } folder ? [.. Processes().Where(p => Under([p.Path], folder)).Select(p => p.Id)] : [];

    /// <summary>Asks the program's window to close, or ends the process when forced. Windows drops the request (not the forced end) when the game runs as administrator: see <see cref="IgnoresCloseRequest"/>.</summary>
    public static Task CloseProcessAsync(int pid, bool force, CancellationToken ct)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (force) p.Kill(); else p.CloseMainWindow();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // it already left
        return Task.CompletedTask;
    }

    private static ProcessStartInfo Shell(string address) => new(address) { UseShellExecute = true };

    /// <summary>True when one of the paths is a file inside <paramref name="folder"/>.</summary>
    public static bool Under(IEnumerable<string> paths, string folder)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return paths.Any(p => p.StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> ProcessPaths() => [.. Processes().Select(p => p.Path)];

    private static IReadOnlyList<(int Id, string Path)> Processes()
    {
        var list = new List<(int, string)>();
        foreach (var proc in Process.GetProcesses())
            using (proc)
                if (PathOf(proc.Id) is { } f) list.Add((proc.Id, f));
        return list;
    }

    private const int ElevationRequired = 740; // ERROR_ELEVATION_REQUIRED

    /// <summary>Limited query: unlike Process.MainModule it also answers for a game running as administrator. Null when Windows refuses.</summary>
    internal static string? PathOf(int pid)
    {
        nint h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == 0) return null;
        try { var s = new StringBuilder(32768); int n = s.Capacity; return QueryFullProcessImageName(h, 0, s, ref n) && n > 0 ? s.ToString() : null; }
        finally { CloseHandle(h); }
    }

    /// <summary>True when the game runs as administrator and Ilmenyx does not: Windows never delivers the close request, only the forced end works.</summary>
    public static bool IgnoresCloseRequest(LibGame g, string? exe) => !Environment.IsPrivilegedProcess && FindPids(g, exe).Any(IsElevated);

    internal static bool IsElevated(int pid)
    {
        nint h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid), token = 0;
        if (h == 0) return false;
        try { return OpenProcessToken(h, 8 /* TOKEN_QUERY */, out token) && GetTokenInformation(token, 20 /* TokenElevation */, out int on, sizeof(int), out _) && on != 0; }
        finally { if (token != 0) CloseHandle(token); CloseHandle(h); }
    }

    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
