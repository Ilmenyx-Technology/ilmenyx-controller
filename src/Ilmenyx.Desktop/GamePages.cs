// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

/// <summary>Construction shared by the full shell and the games-only window for the JOGOS pages.</summary>
public static class GamePages
{
    /// <summary>The platform's library: the one place that picks Windows or Linux discovery.</summary>
    public static IGameLibrary Library(string home) => OperatingSystem.IsWindows() ? new WindowsGameLibrary() : new LinuxGameLibrary(home);

    /// <summary>Steam facts and launch options: on Windows the root comes from the registry and Steam is the steam.exe process.</summary>
    public static SteamInfo Steam(string home)
    {
        if (!OperatingSystem.IsWindows()) return new SteamInfo(home);
        static string? Root() => OperatingSystem.IsWindows() ? new WindowsGameLibrary().SteamRoots().FirstOrDefault() : null;
        return new SteamInfo(home, root: Root,
            isRunning: () => { var found = System.Diagnostics.Process.GetProcessesByName("steam"); foreach (var p in found) p.Dispose(); return found.Length > 0; },
            shutdown: _ => { if (Root() is { } r) { using var p = System.Diagnostics.Process.Start(Path.Combine(r, "steam.exe"), "-shutdown"); } return Task.CompletedTask; });
    }

    public static CompatServices CompatServicesNow()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var steam = Steam(home);
        return new CompatServices(new CompatDatabase(CompatPaths.Folder()), new CompatOnline(CompatPaths.Folder()), () => LinuxCompatHardware.Detect(),
            ct => Task.Run<IReadOnlyList<LibGame>>(() => (OperatingSystem.IsWindows() ? new WindowsGameLibrary().Steam() : new LinuxGameLibrary(home).Steam()).ToList(), ct), steam.GetLaunchOptions, steam.SetLaunchOptions,
            (url, ct) => OperatingSystem.IsLinux() ? DriverTools.OpenUrlAsync(url, ct) : OperatingSystem.IsWindows() && url.StartsWith("https://", StringComparison.Ordinal) ? Task.Run(() => { using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }, ct) : Task.CompletedTask)
        { Profile = id => IlmenyxSettings.Load(IlmenyxSettings.DefaultPath()).GameProfiles.GetValueOrDefault("Steam:" + id) };
    }

    public static IReadOnlyList<(string Id, string Name)> SteamLibraryNow() =>
        (OperatingSystem.IsWindows() ? new WindowsGameLibrary().Steam() : OperatingSystem.IsLinux() ? new LinuxGameLibrary().Steam() : []).Where(g => g.IsSteam && g.Id.All(char.IsAsciiDigit)).DistinctBy(g => g.Id).Select(g => (g.Id, g.Name)).ToList();

    private static IReadOnlyList<string>? steamRoots;
    /// <summary>Cover of a Steam game from Steam's own local cache (portrait first); null when Steam has none. Local files only; call off the UI thread.</summary>
    public static Avalonia.Media.Imaging.Bitmap? SteamArtNow(string appId)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return null;
        steamRoots ??= Library(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).SteamRoots().ToList();
        return steamRoots.Select(r => GameArt.Steam(r, appId, false, portrait: true)).FirstOrDefault(b => b is not null);
    }

    /// <summary>What "Meu PC roda isso?" compares with: CPU/GPU names, RAM, free space of the home disk. Read-only, no sudo; call off the UI thread.</summary>
    public static LocalPc LocalPcNow(string cpuModel, long memoryTotal)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        GpuRaw? gpu = null;
        if (OperatingSystem.IsLinux()) try { gpu = new LinuxGpuCollector().Collect(PciIds.Load()).FirstOrDefault().Raw; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        long? free = null;
        try { free = new DriveInfo(home).AvailableFreeSpace; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (OperatingSystem.IsWindows()) return WindowsHardware.Read(free, L.T("sua pasta pessoal")); // the /proc figures passed in do not exist there
        return new LocalPc(cpuModel, gpu?.Name ?? "", gpu?.VramBytes ?? 0, gpu?.Integrated ?? false, memoryTotal, free, L.T("sua pasta pessoal"), gpu?.Apis.Contains("Vulkan") == true, gpu is { VendorId.Length: > 0, DeviceId.Length: > 0 } ? $"{gpu.VendorId}:{gpu.DeviceId}" : null);
    }
}
