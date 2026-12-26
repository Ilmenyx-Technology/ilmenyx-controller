// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ilmenyx.Core;

[assembly: InternalsVisibleTo("Ilmenyx.Tests")]

namespace Ilmenyx.Platform.Windows;

/// <summary>Where the keys, mouse buttons and steps go: the real one is SendInput; tests record them. Called from a single background thread.</summary>
public interface IInputSink
{
    /// <summary>False when Windows did not take the event (for example, the lock screen or a permission prompt is showing).</summary>
    bool Send(KbmEvent e);
}

/// <summary>
/// "Controller as keyboard and mouse" on Windows. SendInput types into whatever window has the focus, so nothing is pressed unless the game is in front,
/// and everything held is let go as soon as it is not.
/// Limits: the game still sees the original controller (hiding it needs a driver), and Windows silently drops input sent to a window running as
/// administrator when Ilmenyx is not; that includes a key release, if such a window takes the focus while a key is held.
/// </summary>
public sealed class WindowsKeyboardMouse : IAsyncDisposable
{
    private const int TickMs = 4, FocusCheckMs = 50, RetryMs = 1000;
    private readonly WindowsGamepads pads;
    private readonly GamepadInfo pad;
    private readonly KeyboardMouseConfig config;
    private readonly Func<bool> gameInFront;
    private readonly IInputSink sink;
    private readonly BlockingCollection<GamepadState?> states = []; // every state in order, so a quick tap is not lost; null = the pad is gone
    private readonly HashSet<ushort> held = []; // what was really sent as pressed; only the output thread touches it
    private readonly CancellationTokenSource cts = new();
    private readonly Lock gate = new();
    private readonly Task reader, output;
    private Task? stopping;

    /// <param name="gameInFront">Called often, from a background thread: it must be quick and must not wait for the interface.</param>
    public static WindowsKeyboardMouse Start(WindowsGamepads pads, GamepadInfo pad, KeyboardMouseConfig config, Func<bool> gameInFront, IInputSink? sink = null) =>
        new(pads, pad, config, gameInFront, sink ?? new SendInputSink());

    private WindowsKeyboardMouse(WindowsGamepads pads, GamepadInfo pad, KeyboardMouseConfig config, Func<bool> gameInFront, IInputSink sink)
    {
        (this.pads, this.pad, this.config, this.gameInFront, this.sink) = (pads, pad, config, gameInFront, sink);
        output = Task.Factory.StartNew(Output, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        reader = Task.Run(ReadAsync);
        AppDomain.CurrentDomain.ProcessExit += OnExit;
    }

    // Closing Ilmenyx ends the threads without their finally: a held key would stay down.
    private void OnExit(object? _, EventArgs e) => DisposeAsync().AsTask().Wait(1000);

    private async Task ReadAsync()
    {
        var ct = cts.Token; GamepadInfo? now = pad;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                now ??= pads.Enumerate().FirstOrDefault(g => g.Id == pad.Id); // it may come back under another path
                if (now is not null) await pads.RunAsync(now, states.Add, ct);
            }
            catch (Exception) { } // whatever failed, the answer is the same: let go of everything and try again
            if (now is not null) states.Add(null);
            now = null;
            try { await Task.Delay(RetryMs, ct); } catch (OperationCanceledException) { }
        }
    }

    private void Output()
    {
        var ct = cts.Token; var translator = new KeyboardMouseTranslator(config);
        bool ticks = config.UsesMouseOrWheel, fast = ticks && OperatingSystem.IsWindows(), first = true;
        GamepadState? state = null; long last = Stopwatch.GetTimestamp();
        if (fast) timeBeginPeriod(TickMs); // otherwise Windows waits in steps of about 15 ms
        try
        {
            while (true)
            {
                int wait = ticks && state is not null ? TickMs : held.Count > 0 ? FocusCheckMs : Timeout.Infinite;
                if (states.TryTake(out var next, wait, ct)) state = next;
                if (state is null) { ReleaseAll(); translator = new(config); first = true; continue; }
                long now = Stopwatch.GetTimestamp();
                var events = translator.Tick(state, Stopwatch.GetElapsedTime(last, now).TotalSeconds); last = now;
                if (first) { first = false; continue; } // what is already pressed when the pad appears is not a new press
                if (events.Count == 0 && held.Count == 0) continue;
                // The translator also runs out of focus: it remembers what is pressed, so coming back to the game presses nothing by itself.
                if (gameInFront()) foreach (var e in events) Send(e); else ReleaseAll();
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            cts.Cancel(); // after an error the reader has nobody to read for
            for (int i = 0; !ReleaseAll() && i < 20; i++) Thread.Sleep(100);
            if (fast) timeEndPeriod(TickMs);
        }
    }

    private void Send(KbmEvent e)
    {
        if (e.Type != KbmEvent.Key) sink.Send(e);
        else if (e.Value != 0) { held.Add(e.Code); if (!sink.Send(e)) held.Remove(e.Code); } // held first: if Send throws, the key is still let go
        else if (held.Contains(e.Code) && sink.Send(e)) held.Remove(e.Code);
    }

    /// <summary>False when something could not be let go yet; it stays in <see cref="held"/> for the next try.</summary>
    private bool ReleaseAll()
    {
        foreach (var code in held.ToList())
            try { Send(new(KbmEvent.Key, code, 0)); } catch (Exception) { } // one failure must not leave the other keys down
        return held.Count == 0;
    }

    public ValueTask DisposeAsync() { lock (gate) return new(stopping ??= StopAsync()); }

    private async Task StopAsync()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        cts.Cancel();
        try { await Task.WhenAll(output, reader).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { return; } // still in use by a thread: not disposed under it
        catch (Exception) { } // the error already ended the output, with the keys let go
        states.Dispose(); cts.Dispose();
    }

    // ---- focus ----

    private sealed record Front(nint Window, int Pid, string? Path);
    private static volatile Front? front;

    /// <summary>True when the window in front belongs to a program in the game's folder. Cheap enough for every tick: the path is only asked for when the window changes.</summary>
    public static bool GameInFront(LibGame g, string? exe) => ForegroundPath() is { } path && WindowsGameLauncher.IsRunning(g, exe, () => [path]);

    internal static string? ForegroundPath()
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out int pid) == 0) return null;
        var f = front;
        if (f is null || f.Window != window || f.Pid != pid) front = f = new(window, pid, WindowsGameLauncher.PathOf(pid));
        return f.Path;
    }

    // ---- SendInput ----

    private sealed class SendInputSink : IInputSink
    {
        public bool Send(KbmEvent e) => SendInput(1, [ToInput(e)], Marshal.SizeOf<Input>()) == 1;
    }

    private const uint Extended = 1, KeyUp = 2, ScanCode = 8, Move = 1, Wheel = 0x800;

    /// <summary>Scan codes, not virtual keys: many games read DirectInput or Raw Input.</summary>
    internal static Input ToInput(KbmEvent e)
    {
        bool down = e.Value != 0;
        if (e.Type == KbmEvent.Rel) return e.Code switch
        {
            KbmEvent.RelX => Mouse(Move, x: e.Value), KbmEvent.RelY => Mouse(Move, y: e.Value),
            KbmEvent.RelWheel => Mouse(Wheel, data: e.Value * 120), // positive is up on both systems
            _ => throw new ArgumentOutOfRangeException(nameof(e)),
        };
        return e.Code switch
        {
            0x110 => Mouse(down ? 0x02u : 0x04), 0x111 => Mouse(down ? 0x08u : 0x10), 0x112 => Mouse(down ? 0x20u : 0x40),
            _ => new() { Type = 1, Data = new() { Key = new() { Scan = Scan(e.Code, out bool extended), Flags = ScanCode | (extended ? Extended : 0) | (down ? 0 : KeyUp) } } },
        };
        static Input Mouse(uint flags, int x = 0, int y = 0, int data = 0) => new() { Data = new() { Mouse = new() { X = x, Y = y, Data = data, Flags = flags } } };
    }

    /// <summary>evdev took its codes 1 to 88 from scan code set 1; the navigation keys have their own there.</summary>
    private static ushort Scan(ushort evdev, out bool extended)
    {
        extended = evdev > 88;
        return evdev switch
        {
            >= 1 and <= 88 => evdev,
            102 => 0x47, 103 => 0x48, 104 => 0x49, 105 => 0x4B, 106 => 0x4D, 107 => 0x4F, 108 => 0x50, 109 => 0x51, 110 => 0x52, 111 => 0x53,
            _ => throw new ArgumentOutOfRangeException(nameof(evdev)),
        };
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputData { [FieldOffset(0)] public MouseData Mouse; [FieldOffset(0)] public KeyData Key; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseData { public int X, Y, Data; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct KeyData { public ushort VirtualKey, Scan; public uint Flags, Time; public nint Extra; }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
}
