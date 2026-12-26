// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ilmenyx.Platform.Windows;

/// <summary>The real devices: XInput and the HID stack of Windows, shared access, no driver and no administrator.</summary>
public sealed class WindowsPadSource : IPadSource
{
    private readonly object gate = new();
    private readonly Dictionary<string, HidPad?> known = new(StringComparer.OrdinalIgnoreCase); // null: a HID device that is not a pad. Asked only once while it stays plugged in
    private readonly Dictionary<string, (int Output, int Feature)> lengths = new(StringComparer.OrdinalIgnoreCase);

    // ---- HID ----

    public IReadOnlyList<HidPad> ListHid()
    {
        lock (gate)
        {
            var paths = Paths();
            foreach (var gone in known.Keys.Except(paths, StringComparer.OrdinalIgnoreCase).ToList()) known.Remove(gone);
            foreach (var p in paths) if (!known.ContainsKey(p)) known[p] = Describe(p);
            return known.Values.OfType<HidPad>().ToList();
        }
    }

    public IPadDevice Open(string path)
    {
        int output, feature; lock (gate) (output, feature) = lengths.GetValueOrDefault(path);
        const uint Read = 0x80000000, Write = 0x40000000, Overlapped = 0x40000000;
        var h = CreateFile(path, Read | Write, 3, 0, 3, Overlapped, 0); bool write = !h.IsInvalid;
        if (!write) { h.Dispose(); h = CreateFile(path, Read, 3, 0, 3, Overlapped, 0); }
        if (h.IsInvalid) { int error = Marshal.GetLastPInvokeError(); h.Dispose(); throw new IOException(new Win32Exception(error).Message); }
        return new Device(h, write, output, feature);
    }

    private sealed class Device(SafeFileHandle handle, bool write, int outputLength, int featureLength) : IPadDevice
    {
        private readonly FileStream stream = new(handle, write ? FileAccess.ReadWrite : FileAccess.Read, 0, true);
        public bool CanWrite => write;
        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => stream.ReadAsync(buffer, ct);
        public async ValueTask<bool> WriteAsync(byte[] report, CancellationToken ct)
        {
            if (!write) return false;
            if (report.Length < outputLength) Array.Resize(ref report, outputLength); // Windows wants the length of the longest output report
            try { await stream.WriteAsync(report, ct); return true; } catch (IOException) { return false; }
        }
        public void RequestFeature(byte reportId) { var b = new byte[Math.Max(featureLength, 64)]; b[0] = reportId; HidD_GetFeature(handle, b, b.Length); }
        public void Dispose() => stream.Dispose();
    }

    private static List<string> Paths()
    {
        var list = new List<string>();
        HidD_GetHidGuid(out var hid);
        nint set = SetupDiGetClassDevs(in hid, null, 0, 0x12); // present, device interfaces
        if (set == -1) return list;
        try
        {
            var item = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, 0, in hid, i, ref item); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, in item, 0, 0, out int size, 0);
                if (size <= 4) continue;
                nint detail = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail, nint.Size == 8 ? 8 : 6); // cbSize of the fixed part
                    if (SetupDiGetDeviceInterfaceDetail(set, in item, detail, size, out _, 0) && Marshal.PtrToStringUni(detail + 4) is { Length: > 0 } path) list.Add(path);
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    /// <summary>Identity and layout of a HID device, or null when it is not a pad. Opens it with no access rights, which works even for devices another program holds.</summary>
    private HidPad? Describe(string path)
    {
        using var h = CreateFile(path, 0, 3, 0, 3, 0, 0);
        if (h.IsInvalid || !HidD_GetPreparsedData(h, out nint data)) return null;
        try
        {
            var caps = new ushort[32]; // HIDP_CAPS: usage, page, input/output/feature lengths, 17 reserved, then the counts
            if (HidP_GetCaps(data, caps) != Success || caps[1] != 1 || caps[0] is not (4 or 5)) return null;
            var id = new Attributes { Size = Marshal.SizeOf<Attributes>() };
            if (!HidD_GetAttributes(h, ref id)) return null;
            var layout = Layout(data, caps);
            if (!PadParsers.LooksLikePad(layout)) return null;
            lengths[path] = (caps[3], caps[4]);
            return new(path, id.Vid, id.Pid, Text(HidD_GetProductString), Text(HidD_GetSerialNumberString), caps[2], layout);
        }
        finally { HidD_FreePreparsedData(data); }

        string Text(Func<SafeFileHandle, byte[], int, bool> get) { var b = new byte[254]; return get(h, b, b.Length) ? System.Text.Encoding.Unicode.GetString(b).Split('\0')[0].Trim() : ""; }
    }

    /// <summary>
    /// Where each control sits in the report. Windows does not give the bit offsets, so each one is found by writing the control into an empty report (HidP_SetUsageValue,
    /// HidP_SetUsages) and seeing which bits changed. Reports are then parsed without Windows, the same way in tests.
    /// </summary>
    internal static List<HidField> Layout(nint data, ushort[] caps)
    {
        const int Cap = 72; // size of HIDP_VALUE_CAPS and HIDP_BUTTON_CAPS
        var o = new List<HidField>(); int length = caps[2];
        (int Bit, int Bits) Changed(Func<byte[], int> set)
        {
            var r = new byte[length];
            if (set(r) != Success) return default;
            r[0] = 0; int first = -1, last = -1; // byte 0 is the report id
            for (int i = 8; i < length * 8; i++) if ((r[i / 8] >> (i % 8) & 1) != 0) { if (first < 0) first = i; last = i; }
            return first < 0 ? default : (first, last - first + 1);
        }
        ushort count = caps[24]; var values = new byte[count * Cap];
        if (count > 0 && HidP_GetValueCaps(0, values, ref count, data) == Success)
            for (int i = 0; i < count; i++)
            {
                var c = values.AsSpan(i * Cap, Cap);
                ushort page = U16(c, 0), link = U16(c, 6), first = U16(c, 56), last = c[12] != 0 ? U16(c, 58) : first; int size = U16(c, 18), min = I32(c, 40), max = I32(c, 44);
                if (page is not (1 or 2) || size is < 1 or > 31) continue;
                if (max <= min) { min = 0; max = (int)((1L << size) - 1); } // "0..65535" is often declared in 16 bits and read back as -1
                for (int u = first; u <= last && u - first < 32; u++)
                {
                    ushort usage = (ushort)u;
                    if (Changed(r => HidP_SetUsageValue(0, page, link, usage, (uint)((1L << size) - 1), data, r, r.Length)) is { Bits: > 0 } at) o.Add(new(page, u, c[2], at.Bit, size, min, max));
                }
            }
        count = caps[23]; var buttons = new byte[count * Cap];
        // shortcut: only buttons with a bit of their own; the rare pad that sends a list of pressed button numbers shows the wrong ones.
        if (count > 0 && HidP_GetButtonCaps(0, buttons, ref count, data) == Success)
            for (int i = 0; i < count; i++)
            {
                var c = buttons.AsSpan(i * Cap, Cap);
                ushort page = U16(c, 0), link = U16(c, 6), first = U16(c, 56), last = c[12] != 0 ? U16(c, 58) : first;
                if (page != 9) continue;
                for (int u = first; u <= last && u - first < 32; u++)
                {
                    ushort[] usage = [(ushort)u]; int one = 1;
                    if (Changed(r => HidP_SetUsages(0, page, link, usage, ref one, data, r, r.Length)) is { Bits: 1 } at) o.Add(new(page, u, c[2], at.Bit, 1, 0, 1));
                }
            }
        return o;
    }
    private static ushort U16(ReadOnlySpan<byte> b, int at) => BitConverter.ToUInt16(b[at..]);
    private static int I32(ReadOnlySpan<byte> b, int at) => BitConverter.ToInt32(b[at..]);

    private const int Success = 0x00110000; // HIDP_STATUS_SUCCESS
    [StructLayout(LayoutKind.Sequential)] private struct InterfaceData { public int Size; public Guid Class; public int Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Attributes { public int Size; public ushort Vid, Pid, Version; }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out nint data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetProductString(SafeFileHandle h, [Out] byte[] text, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetSerialNumberString(SafeFileHandle h, [Out] byte[] text, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetFeature(SafeFileHandle h, [In, Out] byte[] report, int length);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint data, [Out] ushort[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("hid.dll")] private static extern int HidP_SetUsageValue(int type, ushort page, ushort link, ushort usage, uint value, nint data, [In, Out] byte[] report, int length);
    [DllImport("hid.dll")] private static extern int HidP_SetUsages(int type, ushort page, ushort link, ushort[] usages, ref int count, nint data, [In, Out] byte[] report, int length);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode)] private static extern nint SetupDiGetClassDevs(in Guid cls, string? enumerator, nint window, int flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint device, in Guid cls, int index, ref InterfaceData data);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] private static extern bool SetupDiGetDeviceInterfaceDetail(nint set, in InterfaceData data, nint detail, int size, out int required, nint device);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint set);

    // ---- XInput ----

    [DllImport("xinput1_4.dll", EntryPoint = "#100")] private static extern uint XInputGetStateWithGuide(int slot, [Out] byte[] state);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint XInputGetState(int slot, [Out] byte[] state);
    [DllImport("xinput1_4.dll", EntryPoint = "#108")] private static extern uint XInputGetCapabilitiesEx(int one, int slot, int flags, [Out] byte[] caps);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] private static extern uint XInputGetBatteryInformation(int slot, byte device, [Out] byte[] info);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")] private static extern uint XInputSetState(int slot, ushort[] motors);

    private static bool Call(Func<uint> f) { try { return f() == 0; } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; } }

    public bool XInputState(int slot, Span<byte> state)
    {
        var b = new byte[32]; bool ok; // the version with the central button may write a few bytes past XINPUT_STATE
        try { ok = XInputGetStateWithGuide(slot, b) == 0; }
        catch (EntryPointNotFoundException) { ok = Call(() => XInputGetState(slot, b)); }
        catch (DllNotFoundException) { return false; }
        if (ok) b.AsSpan(0, 16).CopyTo(state);
        return ok;
    }

    /// <summary>The undocumented XInputGetCapabilitiesEx (also used by SDL) is the only call that ties a slot to its USB ids: they follow the 20 bytes of XINPUT_CAPABILITIES.</summary>
    public (int Vid, int Pid)? XInputIds(int slot) { var b = new byte[64]; return Call(() => XInputGetCapabilitiesEx(1, slot, 0, b)) && U16(b, 20) != 0 ? (U16(b, 20), U16(b, 22)) : null; }
    public (int Type, int Level)? XInputBattery(int slot) { var b = new byte[2]; return Call(() => XInputGetBatteryInformation(slot, 0, b)) ? (b[0], b[1]) : null; }
    public bool XInputVibrate(int slot, ushort strong, ushort weak) => Call(() => XInputSetState(slot, [strong, weak]));
}
