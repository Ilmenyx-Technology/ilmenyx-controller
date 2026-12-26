// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Ilmenyx.Platform.Windows;

/// <param name="Name">Package and architecture, e.g. "Visual C++ 2013 (x64)".</param>
/// <param name="Page">Official Microsoft download page; Ilmenyx never downloads or installs it.</param>
/// <param name="Files">The DLLs the game imports and that are not there.</param>
public sealed record MissingRuntime(string Name, string Page, IReadOnlyList<string> Files);

/// <summary>
/// Microsoft runtimes a game imports but the machine lacks, which otherwise shows as a black screen or a silent exit. Only the normal PE import
/// table is read (delay-loaded DLLs may never be used). Game files are untrusted: nothing is loaded or run, and every read is bounded.
/// </summary>
public static partial class MissingRuntimes
{
    private const string VcPage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist", DirectXPage = "https://www.microsoft.com/download/details.aspx?id=35";
    private const int MaxFiles = 512, MaxImports = 1024, MaxName = 260;
    private static readonly EnumerationOptions Listing = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    [GeneratedRegex(@"^(?:(?:msvcp|msvcr|vcomp)(?<vc>100|110|120)|(?:msvcp|vcomp|vcruntime|concrt)(?<vc>140)|mfcm?(?<vc>100|110|120|140)u?|vcruntime(?<vc>140)_(?:1|threads)|msvcp(?<vc>140)_(?:1|2|atomic_wait|codecvt_ids)|(?<dx>d3dx(?:9|10|11)_\d\d|d3dcompiler_(?:3[3-9]|4[0-3])|xinput1_[1-3]|x3daudio1_\d|xaudio2_[0-7]|xapofx1_\d))\.dll$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Known();

    /// <param name="system64">Where 64-bit system DLLs live (System32).</param>
    /// <param name="system32">Where 32-bit system DLLs live (SysWOW64).</param>
    public static IReadOnlyList<MissingRuntime> Find(string exe, string? system64 = null, string? system32 = null)
    {
        if (!File.Exists(exe) || Imports(exe, null) is not { } main) return [];
        var x64 = main.Machine == Machine.Amd64;
        var system = x64 ? system64 ?? Environment.GetFolderPath(Environment.SpecialFolder.System) : system32 ?? Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        if (system.Length == 0) return []; // not Windows: nothing to compare against

        var root = Path.GetDirectoryName(Path.GetFullPath(exe))!;
        var folders = new List<string> { root };
        foreach (var data in Entries(root, directories: true).Where(d => d.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)))
            foreach (var plugins in Named(Entries(data, directories: true), "Plugins"))
                folders.AddRange([plugins, .. Named(Entries(plugins, directories: true), "x86_64", "x86")]);

        var listed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        bool Has(string folder, string name)
        {
            if (!listed.TryGetValue(folder, out var names))
                listed[folder] = names = Entries(folder, directories: false).Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return names.Contains(name);
        }

        var missing = new SortedDictionary<(string Name, string Page), SortedSet<string>>();
        var dlls = folders.SelectMany(f => Entries(f, directories: false)).Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Take(MaxFiles);
        foreach (var file in dlls.Prepend(Path.GetFullPath(exe)))
        {
            if (Imports(file, main.Machine) is not { } pe) continue;
            foreach (var name in pe.Names)
            {
                var m = Known().Match(name);
                if (!m.Success || Has(root, name) || Has(Path.GetDirectoryName(file)!, name) || Has(system, name)) continue;
                var package = m.Groups["dx"].Success ? "DirectX June 2010" : "Visual C++ " + m.Groups["vc"].Value switch { "100" => "2010", "110" => "2012", "120" => "2013", _ => "2015-2022" };
                var key = ($"{package} ({(x64 ? "x64" : "x86")})", m.Groups["dx"].Success ? DirectXPage : VcPage);
                if (!missing.TryGetValue(key, out var files)) missing[key] = files = new(StringComparer.OrdinalIgnoreCase);
                files.Add(name);
            }
        }
        return [.. missing.Select(p => new MissingRuntime(p.Key.Name, p.Key.Page, [.. p.Value]))];
    }

    private static IEnumerable<string> Named(IEnumerable<string> paths, params string[] names) =>
        paths.Where(p => names.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase));

    private static string[] Entries(string folder, bool directories)
    {
        try { return directories ? Directory.GetDirectories(folder, "*", Listing) : Directory.GetFiles(folder, "*", Listing); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    /// <summary>Imported DLL names of an x86/x64 PE; null when unreadable or of another architecture than <paramref name="wanted"/>.</summary>
    private static (Machine Machine, List<string> Names)? Imports(string path, Machine? wanted)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var headers = new PEHeaders(s);
            var machine = headers.CoffHeader.Machine;
            if (machine is not (Machine.I386 or Machine.Amd64) || (wanted is not null && machine != wanted) || headers.PEHeader is not { } pe) return null;

            // A .NET program marked x86 only by its header runs as 64-bit: its architecture cannot be told from here.
            if (wanted is null && machine == Machine.I386 && headers.CorHeader is { } cor && !cor.Flags.HasFlag(CorFlags.Requires32Bit)) return null;

            // Reads at a virtual address, only inside the bytes a section really has in the file.
            int Read(long rva, Span<byte> into)
            {
                foreach (var h in headers.SectionHeaders)
                {
                    long inside = rva - (uint)h.VirtualAddress, size = (uint)h.SizeOfRawData;
                    if (inside < 0 || inside >= size) continue;
                    s.Position = (uint)h.PointerToRawData + inside;
                    var part = into[..(int)Math.Min(into.Length, size - inside)]; // a name may end right at the section's end
                    return s.ReadAtLeast(part, part.Length, throwOnEndOfStream: false);
                }
                return 0;
            }

            var names = new List<string>();
            long at = (uint)pe.ImportTableDirectory.RelativeVirtualAddress;
            Span<byte> descriptor = stackalloc byte[20], text = stackalloc byte[MaxName];
            for (var i = 0; at != 0 && i < MaxImports && Read(at + i * 20L, descriptor) == 20; i++)
            {
                var name = BitConverter.ToUInt32(descriptor[12..]);
                if (name == 0) break;
                var got = text[..Read(name, text)];
                var end = got.IndexOf((byte)0);
                if (end > 0) names.Add(Encoding.ASCII.GetString(got[..end]));
            }
            return (machine, names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or OverflowException) { return null; }
    }
}
