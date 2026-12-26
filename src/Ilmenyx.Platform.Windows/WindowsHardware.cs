// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Ilmenyx.Core;
using Microsoft.Win32;

namespace Ilmenyx.Platform.Windows;

/// <summary>A present display adapter as DXGI reports it.</summary>
public sealed record WinGpu(string Name, uint VendorId, uint DeviceId, ulong DedicatedBytes, bool Software);

/// <summary>
/// What "Meu PC roda isso?" needs from a Windows PC, without administrator, WMI or packages: CPU name from the registry, RAM from the system,
/// display adapters from DXGI. What cannot be read stays empty or zero; nothing is guessed.
/// </summary>
public static partial class WindowsHardware
{
    public static LocalPc Read(long? freeBytes, string freeLabel) =>
        Compose(CpuName(), Gpus(), RamBytes(), freeBytes, freeLabel, File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll")), SystemName());

    /// <summary>Pure part: picks the adapter (dedicated first) and builds the record the comparison reads.</summary>
    public static LocalPc Compose(string cpu, IReadOnlyList<WinGpu> gpus, long ram, long? freeBytes, string freeLabel, bool vulkan, string system)
    {
        var gpu = MainGpu(gpus);
        bool integrated = gpu is not null && IsIntegrated(gpu.VendorId, gpu.Name);
        // The dedicated figure of an integrated GPU is only the firmware carve-out: left out.
        return new LocalPc(cpu.Trim(), gpu?.Name ?? "", integrated ? 0 : gpu?.DedicatedBytes ?? 0, integrated, ram, freeBytes, freeLabel, vulkan,
            gpu is null ? null : $"{gpu.VendorId:x4}:{gpu.DeviceId:x4}", system);
    }

    /// <summary>The dedicated card first. 0x1414 is Microsoft (Basic Render/Basic Display): not a graphics card.</summary>
    public static WinGpu? MainGpu(IReadOnlyList<WinGpu> gpus) =>
        gpus.Where(g => !g.Software && g.VendorId != 0x1414).OrderBy(g => IsIntegrated(g.VendorId, g.Name) ? 1 : 0).ThenByDescending(g => g.DedicatedBytes).FirstOrDefault();

    // shortcut: by name (DXGI does not say); a new integrated naming scheme needs a line here, or D3D12's UMA flag.
    public static bool IsIntegrated(uint vendor, string name) => vendor switch
    {
        0x8086 => !DiscreteArc().IsMatch(name),
        0x1002 => !name.Contains(" RX ", StringComparison.OrdinalIgnoreCase) && (name.TrimEnd().EndsWith("Graphics", StringComparison.OrdinalIgnoreCase) || MobileRadeon().IsMatch(name)),
        _ => false,
    };

    [GeneratedRegex(@"Arc(\(TM\))?( Pro)? [AB]\d{2,3}", RegexOptions.IgnoreCase)] private static partial Regex DiscreteArc();
    [GeneratedRegex(@"Radeon(\(TM\))? \d{3}M\b", RegexOptions.IgnoreCase)] private static partial Regex MobileRadeon();

    /// <summary>"Windows 10 (22H2)"; builds from 22000 on are Windows 11 (the registry's ProductName still says 10 there).</summary>
    public static string SystemName(int build, string? version) => (build >= 22000 ? "Windows 11" : "Windows 10") + (string.IsNullOrWhiteSpace(version) ? "" : $" ({version.Trim()})");

    public static string SystemName() => SystemName(Environment.OSVersion.Version.Build, Registered(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion"));

    public static string CpuName() => Registered(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? "";

    private static string? Registered(string key, string value)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { using var k = Registry.LocalMachine.OpenSubKey(key); return k?.GetValue(value) as string; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    /// <summary>Physical memory Windows can use (a little under the installed amount); 0 when unreadable.</summary>
    public static long RamBytes()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return OperatingSystem.IsWindows() && GlobalMemoryStatusEx(ref m) ? (long)m.TotalPhys : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended; }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    // ---- DXGI: the only source with a 64-bit VRAM figure for the adapters that are present now ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
        public uint LuidLow; public int LuidHigh; public uint Flags;
    }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumAdapters1(nint self, uint index, out nint adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDesc1(nint self, out AdapterDesc desc);

    private static T Method<T>(nint com, int slot) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * nint.Size));

    public static IReadOnlyList<WinGpu> Gpus()
    {
        var found = new List<WinGpu>();
        if (!OperatingSystem.IsWindows() || CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out nint factory) < 0) return found;
        try
        {
            var next = Method<EnumAdapters1>(factory, 12); // IDXGIFactory1::EnumAdapters1
            for (uint i = 0; i < 16 && next(factory, i, out nint adapter) >= 0; i++)
            {
                try
                {
                    if (Method<GetDesc1>(adapter, 10)(adapter, out var d) >= 0) // IDXGIAdapter1::GetDesc1
                        found.Add(new(d.Description.Trim(), d.VendorId, d.DeviceId, d.DedicatedVideo, (d.Flags & 2) != 0));
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return found;
    }
}
