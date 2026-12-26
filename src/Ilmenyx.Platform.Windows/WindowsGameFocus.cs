// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using System.Runtime.InteropServices;
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>Finds the game's window and moves the focus between it and the panel the user just called. Nothing here touches the game's process. Windows only.</summary>
public static class WindowsGameFocus
{
    /// <summary>The window in front when it is the game's, else the game's main window; 0 when it has none (still starting, or Windows does not tell). Lists processes: not for the UI thread.</summary>
    public static nint GameWindow(LibGame g, string? exe)
    {
        nint front = GetForegroundWindow();
        if (WindowsKeyboardMouse.GameInFront(g, exe)) return front;
        foreach (int pid in WindowsGameLauncher.FindPids(g, exe))
            try { using var p = Process.GetProcessById(pid); if (p.MainWindowHandle is not 0 and var h) return h; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // it already left
        return 0;
    }

    /// <summary>The whole monitor the window is on, in pixels; the main one when the window is 0.</summary>
    public static (int X, int Y, int Width, int Height)? MonitorOf(nint window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 1 /* MONITOR_DEFAULTTOPRIMARY */), ref info) ? (info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top) : null;
    }

    /// <summary>
    /// Gives the focus to a window of this thread, right after the user asked for it. A pad press does not count as input for Windows, which then refuses
    /// a plain SetForegroundWindow from the background: sharing the input queue of the window in front for that one call is the usual way around it.
    /// False when Windows still refuses (the window in front runs as administrator, or does not answer).
    /// </summary>
    public static bool Take(nint window)
    {
        nint front = GetForegroundWindow();
        if (front == window) return true;
        uint mine = GetCurrentThreadId(), other = front == 0 ? 0 : GetWindowThreadProcessId(front, out _);
        bool shared = other != 0 && other != mine && !IsHungAppWindow(front) && AttachThreadInput(mine, other, true);
        try { SetForegroundWindow(window); }
        finally { if (shared) AttachThreadInput(mine, other, false); }
        return GetForegroundWindow() == window;
    }

    /// <summary>Puts the game in front again. False when it has no window or Windows refuses the switch.</summary>
    public static bool GiveBack(nint game)
    {
        if (game == 0) return false;
        if (IsIconic(game)) ShowWindowAsync(game, 9 /* SW_RESTORE */); // exclusive fullscreen games minimise when they lose the focus
        return SetForegroundWindow(game);
    }

    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom; public uint Flags; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint fallback);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
