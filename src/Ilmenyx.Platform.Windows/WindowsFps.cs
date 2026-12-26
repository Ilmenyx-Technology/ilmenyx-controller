// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;

namespace Ilmenyx.Platform.Windows;

/// <summary>
/// Measures frames from the outside: a real-time Event Tracing for Windows session that hears each program report "frame presented". Nothing enters
/// the game, no file is written and nothing is shown. Windows only allows it to administrators and to the group of <see cref="WindowsFpsPermission"/>.
/// </summary>
public static class WindowsFps
{
    /// <summary>Always the same name, so one left behind by a crash can be found and ended.</summary>
    public const string SessionName = "Ilmenyx Controller FPS";
    private const string ProbeName = "Ilmenyx Controller FPS (teste)";

    // Provider, the only keyword that carries the present events, and those events (ids and fields from the providers' own manifests).
    internal static readonly (Guid Id, ulong Keyword, ushort[] Events)[] Providers =
    [
        (new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9"), 0x2, [42, 43, 55, 56]), // DXGI: Present and PresentMultiplaneOverlay, start and stop
        (new("783aca0a-790e-4d7f-8451-aa850511c6b9"), 0x2, [1, 2]),           // D3D9: Present start and stop
        (new("802ec45a-1e99-4b83-9920-87c98277ba9d"), 0x1, [184]),            // DxgKrnl: Present, already finished
    ];

    private static readonly Lock gate = new();
    private static volatile FrameCounter[] counters = [];
    private static ulong session;
    private static Thread? reader;
    private static bool exitHooked;
    private static readonly RecordCallback callback = OnRecord; // Windows keeps the pointer: it must outlive every trace

    /// <summary>Feeds the counter until disposed; null when Windows does not allow it. Games measured at the same time share the session.</summary>
    public static IDisposable? Start(FrameCounter counter)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return null;
        lock (gate)
        {
            if (counters.Length == 0 && !Open()) return null;
            counters = [.. counters, counter];
            return new Measurement(counter);
        }
    }

    /// <summary>Whether Windows lets this program measure right now: starts a session with no provider and ends it. 0 = yes, else the Windows error.</summary>
    public static uint Probe()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return 50; // ERROR_NOT_SUPPORTED
        uint error = StartSession(ProbeName, null, RealTime, out ulong handle);
        if (error == 0) Control(handle, null, Stop);
        return error;
    }

    private sealed class Measurement(FrameCounter counter) : IDisposable
    {
        private bool done;
        public void Dispose()
        {
            lock (gate)
            {
                if (done) return;
                done = true;
                // The last game ends the session; the reader delivers what was still buffered before it returns.
                counter.Lost = counters.Length > 1 ? Control(session, null, Query) : Close();
                counters = [.. counters.Where(c => c != counter)];
            }
        }
    }

    private static bool Open()
    {
        uint error = StartSession(SessionName, null, RealTime, out session);
        if (error == 183 /* ERROR_ALREADY_EXISTS: ours, from a crash */) { Control(0, SessionName, Stop); error = StartSession(SessionName, null, RealTime, out session); }
        if (error != 0) return false;
        if (!exitHooked) { exitHooked = true; AppDomain.CurrentDomain.ProcessExit += (_, _) => { if (reader is not null) Control(session, null, Stop); }; }
        // A provider may be missing on some system: one working provider is enough to measure.
        if (Providers.Count(p => Enable(session, p.Id, p.Keyword, p.Events) == 0) > 0 && OpenReader(null, SessionName) is { } trace)
        {
            reader = new Thread(() => { ProcessTrace([trace], 1, 0, 0); CloseTrace(trace); }) { IsBackground = true, Name = "Ilmenyx FPS" };
            reader.Start();
            return true;
        }
        Control(session, null, Stop);
        return false;
    }

    private static long Close()
    {
        long lost = Control(session, null, Stop);
        reader?.Join(3000); reader = null;
        return lost;
    }

    private static void OnRecord(nint record)
    {
        foreach (var c in counters) Read(record, c);
    }

    /// <summary>One EVENT_RECORD (64-bit layout). Fields are packed; a pointer is 4 bytes when the program is 32-bit.</summary>
    private static void Read(nint r, FrameCounter to)
    {
        int size = (ushort)Marshal.ReadInt16(r, 86), id = Marshal.ReadInt16(r, 40), thread = Marshal.ReadInt32(r, 8), pid = Marshal.ReadInt32(r, 12);
        int pointer = (Marshal.ReadInt16(r, 4) & 0x20 /* EVENT_HEADER_FLAG_32_BIT_HEADER */) != 0 ? 4 : 8;
        long time = Marshal.ReadInt64(r, 16); nint data = Marshal.ReadIntPtr(r, 96);
        uint U32(int at) => size >= at + 4 ? (uint)Marshal.ReadInt32(data, at) : 0;
        ulong Pointer(int at) => size < at + pointer ? 0 : pointer == 4 ? U32(at) : (ulong)Marshal.ReadInt64(data, at);
        switch ((uint)Marshal.ReadInt32(r, 24), id) // first part of the provider's GUID
        {
            case (0xca11c036, 42 or 55): to.Begin(FrameSource.Dxgi, pid, thread, Pointer(0), U32(pointer), time); break;
            case (0xca11c036, 43 or 56): to.End(FrameSource.Dxgi, pid, thread, U32(0)); break;
            case (0x783aca0a, 1): to.Begin(FrameSource.D3d9, pid, thread, Pointer(0), 0, time); break; // D3D9 flags have no "test"
            case (0x783aca0a, 2): to.End(FrameSource.D3d9, pid, thread, U32(0)); break;
            // hContext, hWindow, VidPnSourceId, FlipInterval, Flags, ReturnStatus
            case (0x802ec45a, 184): to.Kernel(pid, Pointer(4), U32(4 + pointer + 12), time); break;
        }
    }

    // ---- Windows ----

    internal const uint RealTime = 0x100; // EVENT_TRACE_REAL_TIME_MODE
    internal const uint Query = 0, Stop = 1;
    private const int PropertiesSize = 120, NameBytes = 1024;

    /// <summary>EVENT_TRACE_PROPERTIES (64-bit) with room for the two names after it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Properties
    {
        public uint WnodeSize, ProviderId; public ulong Historical; public long TimeStamp; public Guid Guid; public uint ClientContext, WnodeFlags;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags; public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost; public nint LoggerThread; public uint LogFileNameOffset, LoggerNameOffset;
    }

    private static T WithProperties<T>(Properties p, string? file, Func<nint, T> use)
    {
        nint buffer = Marshal.AllocHGlobal(PropertiesSize + 2 * NameBytes);
        try
        {
            Marshal.Copy(new byte[PropertiesSize + 2 * NameBytes], 0, buffer, PropertiesSize + 2 * NameBytes);
            p.WnodeSize = PropertiesSize + 2 * NameBytes; p.WnodeFlags = 0x20000; // WNODE_FLAG_TRACED_GUID
            p.LoggerNameOffset = PropertiesSize;
            // A query or a stop also writes the file name back; a start with an offset but no name would create a file.
            if (file is not null || p.BufferSize == 0) p.LogFileNameOffset = PropertiesSize + NameBytes;
            Marshal.StructureToPtr(p, buffer, false);
            if (file is not null) Marshal.Copy((file + '\0').ToCharArray(), 0, buffer + PropertiesSize + NameBytes, file.Length + 1);
            return use(buffer);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static uint StartSession(string name, string? file, uint mode, out ulong handle, Guid provider = default)
    {
        ulong h = 0;
        // Clock 1 = QueryPerformanceCounter. A frame is about 100 bytes, so 32 KB buffers are plenty; 64 of them absorb a busy PC (2 MB at most).
        uint error = WithProperties(new() { Guid = provider, ClientContext = 1, BufferSize = 32, MaximumBuffers = 64, LogFileMode = mode, FlushTimer = 1 }, file, p => StartTraceW(out h, name, p));
        handle = h;
        return error;
    }

    /// <summary>Asks about a session or ends it, by handle or by name; returns the records Windows dropped.</summary>
    internal static long Control(ulong handle, string? name, uint code) =>
        WithProperties(new(), null, p =>
        {
            if (ControlTraceW(handle, name, p, code) != 0) return 0L;
            var r = Marshal.PtrToStructure<Properties>(p);
            return r.EventsLost + (long)r.RealTimeBuffersLost * (r.BufferSize * 1024 / 100); // a whole buffer holds about this many
        });

    internal static uint Enable(ulong handle, Guid provider, ulong keyword, ushort[] events)
    {
        // EVENT_FILTER_EVENT_ID: FilterIn, reserved, count, ids. Without it the kernel provider would send hundreds of other events.
        var ids = new byte[4 + 2 * events.Length]; ids[0] = 1; ids[2] = (byte)events.Length;
        Buffer.BlockCopy(events, 0, ids, 4, 2 * events.Length);
        var idsPin = GCHandle.Alloc(ids, GCHandleType.Pinned);
        var filter = GCHandle.Alloc(new Filter { Data = (ulong)idsPin.AddrOfPinnedObject(), Size = (uint)ids.Length, Type = 0x80000200 /* EVENT_FILTER_TYPE_EVENT_ID */ }, GCHandleType.Pinned);
        try
        {
            var p = new EnableParameters { Version = 2, Filters = filter.AddrOfPinnedObject(), FilterCount = 1 };
            uint error = Turn(p);
            // Refused filter (an old Windows, a private session): the DXGI and D3D9 keyword is quiet enough without it, the kernel's is not.
            return error != 0 && keyword == 2 ? Turn(new() { Version = 2 }) : error;
            uint Turn(in EnableParameters with) => EnableTraceEx2(handle, provider, 1 /* EVENT_CONTROL_CODE_ENABLE_PROVIDER */, 0, keyword, 0, 0, with);
        }
        finally { filter.Free(); idsPin.Free(); }
    }

    /// <summary>EVENT_TRACE_LOGFILEW (64-bit, 448 bytes) for a real-time session or, to check the reading without permission, a file.</summary>
    internal static ulong? OpenReader(string? file, string? name)
    {
        nint log = Marshal.AllocHGlobal(448), text = Marshal.StringToHGlobalUni(file ?? name);
        try
        {
            Marshal.Copy(new byte[448], 0, log, 448);
            Marshal.WriteIntPtr(log, file is null ? 8 : 0, text);
            Marshal.WriteInt32(log, 28, unchecked((int)(0x10001000u | (file is null ? 0x100u : 0)))); // event records, raw clock, real time
            Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(callback));
            ulong trace = OpenTraceW(log);
            return trace == ulong.MaxValue ? null : trace;
        }
        finally { Marshal.FreeHGlobal(log); Marshal.FreeHGlobal(text); }
    }

    /// <summary>Reads a trace file with the same code as the real-time session (used by the check that needs no permission).</summary>
    public static bool ReadFile(string file, FrameCounter counter)
    {
        lock (gate)
        {
            if (counters.Length > 0 || OpenReader(file, null) is not { } trace) return false;
            counters = [counter];
            try { return ProcessTrace([trace], 1, 0, 0) == 0; }
            finally { counters = []; CloseTrace(trace); }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Filter { public ulong Data; public uint Size, Type; }
    [StructLayout(LayoutKind.Sequential)] private struct EnableParameters { public uint Version, Property, Flags; public Guid Source; public nint Filters; public uint FilterCount; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void RecordCallback(nint record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint StartTraceW(out ulong handle, string name, nint properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint ControlTraceW(ulong handle, string? name, nint properties, uint code);
    [DllImport("advapi32.dll")] private static extern uint EnableTraceEx2(ulong handle, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, in EnableParameters parameters);
    [DllImport("advapi32.dll")] private static extern ulong OpenTraceW(nint log);
    [DllImport("advapi32.dll")] private static extern uint ProcessTrace(ulong[] traces, uint count, nint from, nint to);
    [DllImport("advapi32.dll")] private static extern uint CloseTrace(ulong trace);
}
