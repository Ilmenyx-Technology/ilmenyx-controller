// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Ilmenyx.Platform.Windows;

public sealed record ShortcutInfo(string Target, string Arguments, string WorkingFolder, string Icon, string Description, int ShowCommand);

/// <summary>.lnk files in the user's own desktop and Start Menu (IShellLink): removing the file removes the shortcut.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsShortcuts
{
    public const int Normal = 1, Minimized = 7;

    public static string DesktopFolder() => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string MenuFolder() => Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    public static string Write(string folder, string fileName, ShortcutInfo s)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, fileName);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(s.Target); link.SetArguments(s.Arguments); link.SetWorkingDirectory(s.WorkingFolder);
            link.SetIconLocation(s.Icon, 0); link.SetDescription(s.Description.Length > 259 ? s.Description[..259] : s.Description); link.SetShowCmd(s.ShowCommand);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
        return path;
    }

    public static ShortcutInfo Read(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var target = new StringBuilder(1024); link.GetPath(target, target.Capacity, 0, 4 /* SLGP_RAWPATH */);
            var args = new StringBuilder(4096); link.GetArguments(args, args.Capacity);
            var folder = new StringBuilder(1024); link.GetWorkingDirectory(folder, folder.Capacity);
            var icon = new StringBuilder(1024); link.GetIconLocation(icon, icon.Capacity, out _);
            var text = new StringBuilder(1024); link.GetDescription(text, text.Capacity);
            link.GetShowCmd(out int show);
            return new(target.ToString(), args.ToString(), folder.ToString(), icon.ToString(), text.ToString(), show);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    /// <summary>A valid Windows file name (without extension) from a game name.</summary>
    public static string SafeName(string name)
    {
        var bad = "<>:\"/\\|?*";
        string clean = new string(name.Select(c => c < 32 || bad.Contains(c) ? ' ' : c).ToArray());
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > 80) clean = clean[..80];
        clean = clean.TrimEnd('.', ' ');
        if (clean.Length == 0) return "Ilmenyx";
        string stem = clean.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsDigit(stem[3]);
        return device ? "_" + clean : clean;
    }

    /// <summary>"Name.lnk", or "Name (1a2b3c).lnk" when another game of the same name already has that file.</summary>
    public static string FileName(string folder, string name, string arguments)
    {
        string plain = SafeName(name) + ".lnk", path = Path.Combine(folder, plain);
        if (!File.Exists(path) || Read(path).Arguments == arguments) return plain;
        return $"{SafeName(name)} ({Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(arguments)))[..6]}).lnk";
    }

    /// <summary>One command-line argument as the C runtime reads it back (spaces, quotes and trailing backslashes survive).</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) return arg;
        var sb = new StringBuilder("\""); int slashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c); slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    /// <summary>An .ico holding one PNG up to 256×256 (Windows reads that since Vista): the Ilmenyx icon for a shortcut, from the app's own asset.</summary>
    public static void WriteIcon(string path, byte[] png)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)1);       // reserved, type icon, one image
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); // 0 = 256 px, no palette
        w.Write((short)1); w.Write((short)32); w.Write(png.Length); w.Write(22);
        w.Write(png);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, nint findData, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
