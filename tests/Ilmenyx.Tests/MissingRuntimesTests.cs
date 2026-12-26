// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Buffers.Binary;
using System.Text;
using Ilmenyx.Platform.Windows;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class MissingRuntimesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ilmenyx-runtimes").FullName;
    private string Game => Path.Combine(_root, "game");
    private string Sys64 => Path.Combine(_root, "sys64");
    private string Sys32 => Path.Combine(_root, "sys32");

    public MissingRuntimesTests()
    {
        foreach (var d in new[] { Game, Sys64, Sys32 }) Directory.CreateDirectory(d);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Smallest PE with one section holding the import table and, optionally, a delay import table.</summary>
    private static byte[] Pe(bool x64, string[] imports, string[]? delayed = null)
    {
        const int Raw = 0x200, Va = 0x1000;
        var b = new byte[Raw + 0x800];
        void U16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), (ushort)v);
        void U32(int at, int v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), (uint)v);
        int optional = 0x58, size = x64 ? 240 : 224, directories = optional + (x64 ? 112 : 96), section = optional + size;
        U16(0, 0x5A4D); U32(0x3C, 0x40); U32(0x40, 0x4550);
        U16(0x44, x64 ? 0x8664 : 0x14C); U16(0x46, 1); U16(0x54, size); U16(0x56, 0x22);
        U16(optional, x64 ? 0x20B : 0x10B); U32(directories - 4, 16);
        Encoding.ASCII.GetBytes(".rdata").CopyTo(b, section);
        U32(section + 8, 0x800); U32(section + 12, Va); U32(section + 16, 0x800); U32(section + 20, Raw);
        var text = 0x400;
        void Table(int directory, int table, int stride, int nameAt, string[] names)
        {
            U32(directories + directory * 8, Va + table); U32(directories + directory * 8 + 4, (names.Length + 1) * stride);
            for (var i = 0; i < names.Length; i++)
            {
                U32(Raw + table + i * stride + nameAt, Va + text);
                Encoding.ASCII.GetBytes(names[i]).CopyTo(b, Raw + text);
                text += names[i].Length + 1;
            }
        }
        Table(1, 0, 20, 12, imports);
        if (delayed is not null) Table(13, 0x200, 32, 4, delayed);
        return b;
    }

    private string Put(string relative, byte[] content)
    {
        var path = Path.Combine(Game, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private IReadOnlyList<MissingRuntime> Find(string exe) => MissingRuntimes.Find(exe, Sys64, Sys32);

    [Theory]
    [InlineData(true, "x64")]
    [InlineData(false, "x86")]
    public void Reports_the_packages_of_the_exe_architecture(bool x64, string arch)
    {
        var found = Find(Put("Game.exe", Pe(x64, ["KERNEL32.dll", "MSVCP120.dll", "MSVCR120.dll", "d3dx9_43.dll", "vcruntime140_1.dll"])));
        Assert.Equal(["DirectX June 2010", "Visual C++ 2013", "Visual C++ 2015-2022"], found.Select(m => m.Name.Replace($" ({arch})", "")));
        Assert.All(found, m => Assert.EndsWith($"({arch})", m.Name));
        Assert.All(found, m => Assert.StartsWith("https://", m.Page));
        Assert.Equal(["MSVCP120.dll", "MSVCR120.dll"], found[1].Files);
    }

    [Fact]
    public void Reads_unity_plugins_and_their_architecture_folders()
    {
        var exe = Put("Game.exe", Pe(true, ["KERNEL32.dll"]));
        Put(Path.Combine("Game_Data", "Plugins", "Glue.dll"), Pe(true, ["MSVCP120.dll"]));
        Put(Path.Combine("Game_Data", "Plugins", "x86_64", "Deep.dll"), Pe(true, ["msvcr100.dll"]));
        Put(Path.Combine("Game_Data", "Plugins", "x86", "Other.dll"), Pe(false, ["msvcr110.dll"])); // other architecture
        Put("Wrong.dll", Pe(false, ["msvcp140.dll"]));
        Put(Path.Combine("Elsewhere", "Far.dll"), Pe(true, ["msvcp140.dll"]));
        Assert.Equal(["Visual C++ 2010 (x64)", "Visual C++ 2013 (x64)"], Find(exe).Select(m => m.Name));
    }

    [Fact]
    public void A_dll_next_to_the_game_the_importer_or_in_the_system_satisfies()
    {
        var exe = Put("Game.exe", Pe(true, ["MSVCP120.dll", "MSVCR120.dll"]));
        Put(Path.Combine("Game_Data", "Plugins", "Glue.dll"), Pe(true, ["vcomp120.dll", "mfc120u.dll"]));
        Put("msvcp120.DLL", []);
        Put(Path.Combine("Game_Data", "Plugins", "vcomp120.dll"), []);
        File.WriteAllBytes(Path.Combine(Sys64, "msvcr120.dll"), []);
        File.WriteAllBytes(Path.Combine(Sys32, "mfc120u.dll"), []); // 32-bit folder does not help an x64 game
        Assert.Equal(["mfc120u.dll"], Assert.Single(Find(exe)).Files);
    }

    [Fact]
    public void Ignores_delay_loaded_and_unknown_dlls()
    {
        var exe = Put("Game.exe", Pe(true, ["steam_api64.dll", "msvcp120d.dll", "xinput1_4.dll"], delayed: ["MSVCP120.dll"]));
        Assert.Empty(Find(exe));
    }

    [Fact]
    public void Reads_a_name_that_ends_where_the_section_ends()
    {
        var pe = Pe(true, ["x.dll"]);
        "MSVCP120.dll\0"u8.CopyTo(pe.AsSpan(pe.Length - 13));
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(0x200 + 12), 0x1000 + 0x800 - 13);
        Assert.Equal(["MSVCP120.dll"], Assert.Single(Find(Put("Game.exe", pe))).Files);
    }

    [Fact]
    public void Broken_files_are_ignored()
    {
        var good = Pe(true, ["MSVCP120.dll"]);
        var exe = Put("Game.exe", good);
        Put("garbage.dll", Encoding.ASCII.GetBytes("MZ not a PE at all, just text that goes on for a while"));
        Put("empty.dll", []);
        for (var cut = 1; cut < good.Length; cut += 37) Put($"cut{cut}.dll", good[..cut]);
        var wild = Pe(true, ["MSVCR120.dll"]);
        wild.AsSpan(0x200 + 12, 4).Fill(0xFF); // name address far outside the file
        Put("wild.dll", wild);
        Assert.Equal(["MSVCP120.dll"], Assert.Single(Find(exe)).Files);
        Assert.Empty(Find(Put("Broken.exe", good[..100])));
        Assert.Empty(Find(Path.Combine(Game, "nothing.exe")));
    }
}
