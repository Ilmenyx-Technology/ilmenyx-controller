// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ilmenyx.Platform.Windows;

/// <summary>
/// Turns an Avalonia window into a notification overlay: never takes focus (a game keeps the keyboard), stays out of Alt+Tab, passes every
/// click through to what is underneath and sits above other windows. Works over a windowed or borderless game; a game in exclusive fullscreen
/// owns the display and nothing (including the Windows toast) is drawn above it.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsOverlay
{
    private const int GwlExStyle = -20;
    private const long WsExTopmost = 0x8, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10, LwaAlpha = 0x2;
    private static readonly nint HwndTopmost = -1;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr64(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr64(nint hwnd, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong32(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    /// <summary>The extended style of an overlay window, from the one it has now. Pure, for tests.</summary>
    public static long OverlayStyle(long current) => current | WsExTopmost | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;

    /// <summary>Applies the overlay style and puts the window on top without activating it. False when the handle is not a window.</summary>
    public static bool MakeOverlay(nint hwnd)
    {
        if (hwnd == 0) return false;
        try
        {
            if (nint.Size == 8) SetWindowLongPtr64(hwnd, GwlExStyle, (nint)OverlayStyle(GetWindowLongPtr64(hwnd, GwlExStyle)));
            else SetWindowLong32(hwnd, GwlExStyle, (int)OverlayStyle(GetWindowLong32(hwnd, GwlExStyle)));
            SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha); // a layered window draws nothing until it has attributes; 255 = fully opaque, Avalonia's own per-pixel transparency stays
            return SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
