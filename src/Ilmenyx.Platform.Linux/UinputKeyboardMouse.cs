// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Virtual keyboard+mouse through /dev/uinput, driven by a grabbed pad (only while a game opened by Ilmenyx runs). Method and limits: docs/controles.md.
// Tests never construct it: they exercise KeyboardMouseTranslator and the byte builders.
using System.Diagnostics;
using Ilmenyx.Core;
using Microsoft.Win32.SafeHandles;
using static Ilmenyx.Platform.Linux.LinuxGamepads;

namespace Ilmenyx.Platform.Linux;

public sealed class UinputKeyboardMouse : IEmulatedPad
{
    private readonly SafeFileHandle physHandle, uiHandle;
    private readonly int physFd, uiFd;
    private readonly KeyboardMouseTranslator translator;
    private readonly bool needsTicks;
    private readonly GamepadAccumulator acc;
    private readonly CancellationTokenSource cts = new();
    private readonly Task loop;
    private bool grabbed, created, cleaned;
    private int disposed;

    public static IEmulatedPad Open(GamepadInfo physical, KeyboardMouseConfig config)
    {
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess) throw new IOException(L.T("A emulação só funciona no Linux de 64 bits."));
        var phys = File.OpenHandle(physical.EventPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        SafeFileHandle? ui = null;
        try { ui = File.OpenHandle("/dev/uinput", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); return new UinputKeyboardMouse(physical, config, phys, ui); }
        catch { ui?.Dispose(); phys.Dispose(); throw; }
    }

    private unsafe UinputKeyboardMouse(GamepadInfo physical, KeyboardMouseConfig config, SafeFileHandle phys, SafeFileHandle ui)
    {
        physHandle = phys; uiHandle = ui; physFd = (int)phys.DangerousGetHandle(); uiFd = (int)ui.DangerousGetHandle();
        translator = new KeyboardMouseTranslator(config); needsTicks = config.UsesMouseOrWheel;
        try
        {
            acc = new GamepadAccumulator(ReadRanges(physFd), physical.Family == GamepadFamily.Xbox);
            var keys = new byte[96];
            fixed (byte* kp = keys) if (IoctlPtr(physFd, IoctlCode(2, keys.Length, 0x18), kp) == 0) acc.ApplyKeyBitmap(keys);
            Bit(Uinput.SetEvBit, Uinput.EvKey); Bit(Uinput.SetEvBit, Uinput.EvRel); Bit(Uinput.SetEvBit, Uinput.EvSyn);
            foreach (var code in KbmKeys.AllCodes) Bit(Uinput.SetKeyBit, code);
            foreach (int rel in new[] { (int)KbmEvent.RelX, KbmEvent.RelY, KbmEvent.RelWheel }) Bit(Uinput.SetRelBit, rel);
            var setup = Uinput.Setup("Ilmenyx teclado e mouse virtual", 0x1209, 0x0001, 0x0100, 0);
            fixed (byte* p = setup) if (IoctlPtr(uiFd, Uinput.DevSetup, p) != 0) throw new IOException(L.T("O /dev/uinput recusou a configuração do controle virtual."));
            fixed (byte* ph = Uinput.PhysBytes()) _ = IoctlPtr(uiFd, Uinput.SetPhys, ph); // only a hint for discovery; failure is harmless
            if (IoctlPtr(uiFd, Uinput.DevCreate, null) != 0) throw new IOException(L.T("O /dev/uinput recusou a configuração do controle virtual.")); created = true;
            if (IoctlInt(physFd, Uinput.EviocGrab, 1) != 0) throw new IOException(L.T($"Não consegui reservar {physical.Name} (outro programa já o usa?)."));
            grabbed = true;
        }
        catch { Cleanup(); throw; }
        loop = Task.Run(Run);
    }

    private void Bit(nuint request, int value) { if (IoctlInt(uiFd, request, value) != 0) throw new IOException(L.T("O /dev/uinput recusou a configuração do controle virtual.")); }

    private unsafe void Send(IReadOnlyList<KbmEvent> events)
    {
        if (events.Count == 0) return;
        var b = Uinput.Batch([.. events.Select(e => new EvOut(e.Type, e.Code, e.Value))]);
        fixed (byte* p = b) write(uiFd, p, (nuint)b.Length);
    }

    private unsafe void Run()
    {
        var ct = cts.Token; var buf = new byte[InputEvent.Size * 64];
        var fds = stackalloc PollFd[1];
        var clock = Stopwatch.StartNew(); double last = 0;
        void Step() { double now = clock.Elapsed.TotalSeconds; Send(translator.Tick(acc.Snapshot(), now - last)); last = now; }
        try
        {
            fixed (byte* bp = buf)
                while (!ct.IsCancellationRequested)
                {
                    fds[0] = new PollFd { Fd = physFd, Events = 1 };
                    int pr = poll(fds, 1, needsTicks ? 4 : 200); // 250 Hz while a mouse or wheel may be moving (a held stick sends no events)
                    if (pr < 0 || (fds[0].Revents & ~1) != 0) break; // error or unplugged
                    if (pr == 0) { if (needsTicks) Step(); else last = clock.Elapsed.TotalSeconds; continue; }
                    nint n = read(physFd, bp, (nuint)buf.Length);
                    if (n <= 0) break;
                    for (int o = 0; o + InputEvent.Size <= n; o += InputEvent.Size)
                    {
                        var e = InputEvent.Decode(buf.AsSpan(o, InputEvent.Size));
                        if (e.Type == GamepadAccumulator.EvSyn && e.Code == 0) Step(); else acc.Apply(e);
                    }
                }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        finally { Cleanup(); }
    }

    /// <summary>Grab released, virtual device destroyed (the kernel lifts any key still down), handles closed.</summary>
    private unsafe void Cleanup()
    {
        if (cleaned) return; cleaned = true;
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
