// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Virtual Xbox pad through /dev/uinput (only while a game opened by Ilmenyx runs). Method and limits: docs/controles.md.
// Struct layouts follow linux/uinput.h and linux/input.h (64-bit). Tests only exercise the byte builders and the mapper, never a device.
using System.Buffers.Binary;
using System.Text;
using Ilmenyx.Core;
using Microsoft.Win32.SafeHandles;
using static Ilmenyx.Platform.Linux.LinuxGamepads;

namespace Ilmenyx.Platform.Linux;

public readonly record struct EvOut(ushort Type, ushort Code, int Value);

/// <summary>ioctl numbers and byte builders for /dev/uinput.</summary>
public static class Uinput
{
    public const ushort EvSyn = 0, EvKey = 1, EvAbs = 3, EvRel = 2, EvFf = 0x15, EvUinput = 0x0101, UiFfUpload = 1, UiFfErase = 2, FfRumble = 0x50, FfGain = 0x60;
    public const int SetupSize = 92, AbsSetupSize = 28, FfEffectSize = 48, FfUploadSize = 104, FfEraseSize = 12, MaxFfEffects = 16;
    /// <summary>A game may ask for an endless rumble (length 0) or a very long one: forwarded effects are capped at this length.</summary>
    public const int MaxForwardedRumbleMs = 10_000;

    private static nuint Ioc(uint dir, char type, int nr, int size) => (nuint)((dir << 30) | ((uint)size << 16) | ((uint)type << 8) | (uint)nr);
    public static readonly nuint SetEvBit = Ioc(1, 'U', 100, 4), SetKeyBit = Ioc(1, 'U', 101, 4), SetAbsBit = Ioc(1, 'U', 103, 4), SetRelBit = Ioc(1, 'U', 102, 4), SetFfBit = Ioc(1, 'U', 107, 4),
        DevSetup = Ioc(1, 'U', 3, SetupSize), AbsSetup = Ioc(1, 'U', 4, AbsSetupSize), DevCreate = Ioc(0, 'U', 1, 0), DevDestroy = Ioc(0, 'U', 2, 0),
        BeginFfUpload = Ioc(3, 'U', 200, FfUploadSize), EndFfUpload = Ioc(1, 'U', 201, FfUploadSize),
        BeginFfErase = Ioc(3, 'U', 202, FfEraseSize), EndFfErase = Ioc(1, 'U', 203, FfEraseSize),
        SetPhys = Ioc(1, 'U', 108, 8), EviocGrab = Ioc(1, 'E', 0x90, 4);
    /// <summary>Phys of every virtual device Ilmenyx creates, so discovery can skip them (not a physical controller).</summary>
    public const string VirtualPhys = "ilmenyx-virtual";
    public static byte[] PhysBytes() => Encoding.ASCII.GetBytes(VirtualPhys + "\0");

    /// <summary>struct uinput_setup: input_id {bustype, vendor, product, version} (4 x u16), name[80], ff_effects_max (u32).</summary>
    public static byte[] Setup(string name, ushort vid, ushort pid, ushort version, uint ffEffectsMax)
    {
        var b = new byte[SetupSize];
        BinaryPrimitives.WriteUInt16LittleEndian(b, 3); // BUS_USB
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), vid);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), pid);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), version);
        Encoding.ASCII.GetBytes(name.AsSpan(0, Math.Min(name.Length, 79)), b.AsSpan(8, 79)); // NUL-terminated inside the 80 bytes
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(88), ffEffectsMax);
        return b;
    }

    /// <summary>struct uinput_abs_setup: code (u16, 2 bytes padding) then input_absinfo {value, min, max, fuzz, flat, resolution} (6 x s32).</summary>
    public static byte[] AbsSetupBytes(ushort code, int min, int max, int fuzz, int flat)
    {
        var b = new byte[AbsSetupSize];
        BinaryPrimitives.WriteUInt16LittleEndian(b, code);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), min); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), max);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), fuzz); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20), flat);
        return b;
    }

    /// <summary>struct input_event (24 bytes, time left zero: the kernel stamps it).</summary>
    public static byte[] Event(ushort type, ushort code, int value)
    {
        var b = new byte[InputEvent.Size];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16), type); BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), code); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20), value);
        return b;
    }

    /// <summary>The events followed by one SYN_REPORT, ready for a single write().</summary>
    public static byte[] Batch(IReadOnlyList<EvOut> events)
    {
        var b = new byte[(events.Count + 1) * InputEvent.Size];
        for (int i = 0; i < events.Count; i++) Event(events[i].Type, events[i].Code, events[i].Value).CopyTo(b, i * InputEvent.Size);
        Event(EvSyn, 0, 0).CopyTo(b, events.Count * InputEvent.Size);
        return b;
    }

    // struct uinput_ff_upload: request_id u32, retval s32, effect (48), old (48). The ff_effect fields are those RumbleAsync already writes.
    public static byte[] FfUploadRequest(uint requestId) { var b = new byte[FfUploadSize]; BinaryPrimitives.WriteUInt32LittleEndian(b, requestId); return b; }
    public static ReadOnlySpan<byte> FfUploadEffect(byte[] upload) => upload.AsSpan(8, FfEffectSize);
    public static void SetRetval(byte[] s, int retval) => BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(4), retval);
    public static byte[] FfEraseRequest(uint requestId) { var b = new byte[FfEraseSize]; BinaryPrimitives.WriteUInt32LittleEndian(b, requestId); return b; }
    public static uint FfEraseEffectId(byte[] erase) => BinaryPrimitives.ReadUInt32LittleEndian(erase.AsSpan(8));

    /// <summary>Copy of a ff_effect for the physical pad: id replaced (-1 = new), rumble length capped (0 or above the cap becomes the cap).</summary>
    public static byte[] ForwardEffect(ReadOnlySpan<byte> effect, short physicalId)
    {
        var e = effect.ToArray();
        BinaryPrimitives.WriteInt16LittleEndian(e.AsSpan(2), physicalId);
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(e.AsSpan(10));
        if (len == 0 || len > MaxForwardedRumbleMs) BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(10), MaxForwardedRumbleMs);
        return e;
    }
}

/// <summary>Physical canonical state to xpad events (buttons, sticks, triggers, hat), emitting only what changed.</summary>
public sealed class XboxMapper
{
    public const ushort AbsX = 0, AbsY = 1, AbsZ = 2, AbsRx = 3, AbsRy = 4, AbsRz = 5, AbsHat0X = 0x10, AbsHat0Y = 0x11;

    /// <summary>Canonical name to the xpad key code. Linux names the Xbox X and Y buttons BTN_X (0x133) and BTN_Y (0x134), which sit where
    /// <see cref="GamepadButtons.North"/> and <see cref="GamepadButtons.West"/> are on a PlayStation layout, so West (square) becomes X and North (triangle) becomes Y.</summary>
    public static readonly IReadOnlyDictionary<string, ushort> Buttons = new Dictionary<string, ushort>
    {
        [GamepadButtons.South] = 0x130, [GamepadButtons.East] = 0x131, [GamepadButtons.West] = 0x133, [GamepadButtons.North] = 0x134,
        [GamepadButtons.L1] = 0x136, [GamepadButtons.R1] = 0x137, [GamepadButtons.Select] = 0x13a, [GamepadButtons.Start] = 0x13b, [GamepadButtons.Guide] = 0x13c,
        [GamepadButtons.L3] = 0x13d, [GamepadButtons.R3] = 0x13e,
    };

    /// <summary>xpad axis ranges: code, min, max, fuzz, flat.</summary>
    public static readonly IReadOnlyList<(ushort Code, int Min, int Max, int Fuzz, int Flat)> Axes =
    [
        (AbsX, -32768, 32767, 16, 128), (AbsY, -32768, 32767, 16, 128), (AbsRx, -32768, 32767, 16, 128), (AbsRy, -32768, 32767, 16, 128),
        (AbsZ, 0, 255, 0, 0), (AbsRz, 0, 255, 0, 0), (AbsHat0X, -1, 1, 0, 0), (AbsHat0Y, -1, 1, 0, 0),
    ];

    private readonly Dictionary<ushort, int> axes = Axes.ToDictionary(a => a.Code, _ => 0);
    private readonly HashSet<ushort> down = [];
    private readonly ControllerCorrections corr;
    public XboxMapper(ControllerCorrections? corrections = null) { corr = corrections ?? ControllerCorrections.None; }
    public XboxMapper(double deadzone) : this(ControllerCorrections.Of(deadzone, null, null)) { }

    public static int Stick(double v) => (int)Math.Round(Math.Clamp(v, -1, 1) * (v < 0 ? 32768 : 32767));
    public static int Trigger(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);

    public IReadOnlyList<EvOut> Diff(GamepadState s)
    {
        if (corr.Remap.Count > 0) s = s with { Buttons = GamepadButtons.Remap(s.Buttons, corr.Remap) };
        var o = new List<EvOut>();
        foreach (var (name, code) in Buttons)
        {
            bool now = s.Buttons.Contains(name);
            if (now ? down.Add(code) : down.Remove(code)) o.Add(new(Uinput.EvKey, code, now ? 1 : 0));
        }
        var (lx, ly) = GamepadMath.ApplyResponse(s.LeftX ?? 0, s.LeftY ?? 0, corr.Deadzone, corr.Curve);
        var (rx, ry) = GamepadMath.ApplyResponse(s.RightX ?? 0, s.RightY ?? 0, corr.Deadzone, corr.Curve);
        Axis(o, AbsX, Stick(lx)); Axis(o, AbsY, Stick(ly)); Axis(o, AbsRx, Stick(rx)); Axis(o, AbsRy, Stick(ry));
        Axis(o, AbsZ, Trigger(GamepadView.Trigger(s, true))); Axis(o, AbsRz, Trigger(GamepadView.Trigger(s, false)));
        Axis(o, AbsHat0X, (s.Buttons.Contains(GamepadButtons.DPadRight) ? 1 : 0) - (s.Buttons.Contains(GamepadButtons.DPadLeft) ? 1 : 0));
        Axis(o, AbsHat0Y, (s.Buttons.Contains(GamepadButtons.DPadDown) ? 1 : 0) - (s.Buttons.Contains(GamepadButtons.DPadUp) ? 1 : 0));
        return o;
    }

    private void Axis(List<EvOut> o, ushort code, int v) { if (axes[code] != v) { axes[code] = v; o.Add(new(Uinput.EvAbs, code, v)); } }
}

/// <summary>One virtual pad bound to one physical pad (grabbed while active). Never constructed by tests.</summary>
public sealed class UinputGamepad : IEmulatedPad
{
    private readonly GamepadInfo physical;
    private readonly SafeFileHandle physHandle, uiHandle;
    private readonly int physFd, uiFd;
    private readonly XboxMapper mapper;
    private readonly GamepadAccumulator acc;
    private readonly CancellationTokenSource cts = new();
    private readonly Dictionary<short, short> effectMap = []; // virtual effect id -> physical effect id
    private readonly Task loop;
    private bool grabbed, created, cleaned;
    private int disposed;

    public GamepadInfo Physical => physical;

    public static bool HasAccess()
    {
        try { using var h = File.OpenHandle("/dev/uinput", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static UinputGamepad Open(GamepadInfo physical, EmulationIdentity id, ControllerCorrections corrections)
    {
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess) throw new IOException(L.T("A emulação só funciona no Linux de 64 bits."));
        var phys = File.OpenHandle(physical.EventPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        SafeFileHandle? ui = null;
        try
        {
            ui = File.OpenHandle("/dev/uinput", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return new UinputGamepad(physical, id, corrections, phys, ui);
        }
        catch { ui?.Dispose(); phys.Dispose(); throw; }
    }

    private unsafe UinputGamepad(GamepadInfo physical, EmulationIdentity id, ControllerCorrections corrections, SafeFileHandle phys, SafeFileHandle ui)
    {
        this.physical = physical; physHandle = phys; uiHandle = ui; physFd = (int)phys.DangerousGetHandle(); uiFd = (int)ui.DangerousGetHandle();
        mapper = new XboxMapper(corrections);
        try
        {
            acc = new GamepadAccumulator(ReadRanges(physFd), physical.Family == GamepadFamily.Xbox);
            var keys = new byte[96];
            fixed (byte* kp = keys) if (IoctlPtr(physFd, IoctlCode(2, keys.Length, 0x18), kp) == 0) acc.ApplyKeyBitmap(keys);
            SetBit(Uinput.SetEvBit, Uinput.EvKey); SetBit(Uinput.SetEvBit, Uinput.EvAbs); SetBit(Uinput.SetEvBit, Uinput.EvFf); SetBit(Uinput.SetEvBit, Uinput.EvSyn);
            foreach (var code in XboxMapper.Buttons.Values) SetBit(Uinput.SetKeyBit, code);
            foreach (var (code, min, max, fuzz, flat) in XboxMapper.Axes) { SetBit(Uinput.SetAbsBit, code); Ioctl(Uinput.AbsSetup, Uinput.AbsSetupBytes(code, min, max, fuzz, flat)); }
            SetBit(Uinput.SetFfBit, Uinput.FfRumble);
            Ioctl(Uinput.DevSetup, Uinput.Setup(id.Name, (ushort)id.Vid, (ushort)id.Pid, 0x0110, Uinput.MaxFfEffects));
            try { Ioctl(Uinput.SetPhys, Uinput.PhysBytes()); } catch (IOException) { } // only a hint for discovery
            IoctlOn(uiFd, Uinput.DevCreate, null); created = true;
            // The virtual pad exists before the real one disappears for the game.
            if (IoctlInt(physFd, Uinput.EviocGrab, 1) != 0) throw new IOException(L.T($"Não consegui reservar {physical.Name} (outro programa já o usa?)."));
            grabbed = true;
            Send(mapper.Diff(acc.Snapshot()));
        }
        catch { Cleanup(); throw; }
        loop = Task.Run(Run);
    }

    private void SetBit(nuint request, int value) { if (IoctlInt(uiFd, request, value) != 0) throw new IOException(L.T("O /dev/uinput recusou a configuração do controle virtual.")); }
    private unsafe void Ioctl(nuint request, byte[] arg) => IoctlOn(uiFd, request, arg);
    private static unsafe void IoctlOn(int fd, nuint request, byte[]? arg)
    {
        int r;
        if (arg is null) r = IoctlPtr(fd, request, null); else fixed (byte* p = arg) r = IoctlPtr(fd, request, p);
        if (r != 0) throw new IOException(L.T("O /dev/uinput recusou a configuração do controle virtual."));
    }

    private unsafe void Send(IReadOnlyList<EvOut> events)
    {
        if (events.Count == 0) return;
        var b = Uinput.Batch(events);
        fixed (byte* p = b) write(uiFd, p, (nuint)b.Length);
    }

    private unsafe void Run()
    {
        var ct = cts.Token; var buf = new byte[InputEvent.Size * 64];
        var fds = stackalloc PollFd[2];
        try
        {
            fixed (byte* bp = buf)
                while (!ct.IsCancellationRequested)
                {
                    fds[0] = new PollFd { Fd = physFd, Events = 1 }; fds[1] = new PollFd { Fd = uiFd, Events = 1 };
                    int pr = poll(fds, 2, 200);
                    if (pr == 0) continue;
                    if (pr < 0) break;
                    if ((fds[0].Revents & ~1) != 0) break; // unplugged
                    if ((fds[0].Revents & 1) != 0)
                    {
                        nint n = read(physFd, bp, (nuint)buf.Length);
                        if (n <= 0) break;
                        for (int o = 0; o + InputEvent.Size <= n; o += InputEvent.Size)
                        {
                            var e = InputEvent.Decode(buf.AsSpan(o, InputEvent.Size));
                            if (e.Type == GamepadAccumulator.EvSyn && e.Code == 0) Send(mapper.Diff(acc.Snapshot())); else acc.Apply(e);
                        }
                    }
                    if ((fds[1].Revents & 1) != 0)
                    {
                        nint n = read(uiFd, bp, (nuint)buf.Length);
                        for (int o = 0; n > 0 && o + InputEvent.Size <= n; o += InputEvent.Size) HandleVirtual(InputEvent.Decode(buf.AsSpan(o, InputEvent.Size)));
                    }
                }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        finally { Cleanup(); }
    }

    /// <summary>Game side of the virtual pad: rumble uploads, erases and plays are forwarded to the grabbed physical pad (writes from another fd would be dropped by the grab).</summary>
    private unsafe void HandleVirtual(InputEvent e)
    {
        if (e.Type == Uinput.EvUinput && e.Code == Uinput.UiFfUpload)
        {
            var up = Uinput.FfUploadRequest((uint)e.Value); int retval = -22; // EINVAL
            fixed (byte* p = up) if (IoctlPtr(uiFd, Uinput.BeginFfUpload, p) != 0) return;
            var effect = Uinput.FfUploadEffect(up);
            if (BinaryPrimitives.ReadUInt16LittleEndian(effect) == Uinput.FfRumble)
            {
                short vid = BinaryPrimitives.ReadInt16LittleEndian(effect[2..]);
                var fwd = Uinput.ForwardEffect(effect, effectMap.GetValueOrDefault(vid, (short)-1));
                int r; fixed (byte* p = fwd) r = IoctlPtr(physFd, IoctlCode(1, Uinput.FfEffectSize, 0x80), p);
                if (r == 0) { effectMap[vid] = BinaryPrimitives.ReadInt16LittleEndian(fwd.AsSpan(2)); retval = 0; } else retval = -5; // EIO
            }
            Uinput.SetRetval(up, retval);
            fixed (byte* p = up) IoctlPtr(uiFd, Uinput.EndFfUpload, p);
        }
        else if (e.Type == Uinput.EvUinput && e.Code == Uinput.UiFfErase)
        {
            var er = Uinput.FfEraseRequest((uint)e.Value);
            fixed (byte* p = er) if (IoctlPtr(uiFd, Uinput.BeginFfErase, p) != 0) return;
            short vid = (short)Uinput.FfEraseEffectId(er);
            if (effectMap.Remove(vid, out var pid)) IoctlInt(physFd, IoctlCode(1, 4, 0x81), pid);
            Uinput.SetRetval(er, 0);
            fixed (byte* p = er) IoctlPtr(uiFd, Uinput.EndFfErase, p);
        }
        else if (e.Type == Uinput.EvFf)
        {
            ushort code = e.Code == Uinput.FfGain ? e.Code : effectMap.TryGetValue((short)e.Code, out var pid) ? (ushort)pid : (ushort)0xFFFF;
            if (code == 0xFFFF) return;
            var b = Uinput.Event(Uinput.EvFf, code, e.Value);
            fixed (byte* p = b) write(physFd, p, (nuint)b.Length);
        }
    }

    /// <summary>Everything given back, each step on its own: effects stopped and erased, grab released, virtual pad destroyed, handles closed.</summary>
    private unsafe void Cleanup()
    {
        if (cleaned) return; cleaned = true;
        foreach (var pid in effectMap.Values)
        {
            try { var stop = Uinput.Event(Uinput.EvFf, (ushort)pid, 0); fixed (byte* p = stop) write(physFd, p, (nuint)stop.Length); IoctlInt(physFd, IoctlCode(1, 4, 0x81), pid); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
        if (grabbed) { try { IoctlInt(physFd, Uinput.EviocGrab, 0); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } }
        if (created) { try { IoctlPtr(uiFd, Uinput.DevDestroy, null); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } }
        uiHandle.Dispose(); physHandle.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        cts.Cancel();
        try { await loop.WaitAsync(TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
        cts.Dispose();
    }
}
