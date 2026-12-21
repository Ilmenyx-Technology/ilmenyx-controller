// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

public enum DisplayBackend { Auto, X11, Wayland }

/// <summary>Explicit composition-root choice. Native Wayland never falls back silently to X11.</summary>
public static class DesktopBackend
{
    public const string EnvironmentVariable = "ILMENYX_DISPLAY_BACKEND";
    public const string LegacyEnvironmentVariable = "SILEX_DISPLAY_BACKEND";
    /// <summary>Reverse-DNS app ID (packaging/linux): X11 WM_CLASS and Wayland app_id, so the desktop matches windows to the .desktop entry and icon.</summary>
    public const string AppId = "io.github.ilmenyx_technology.IlmenyxController";
    /// <summary>Window class (X11 WM_CLASS / Wayland app_id) of the games-only window: it matches ilmenyx-jogos.desktop, so the dock shows that shortcut's icon and keeps the window apart from the main one.</summary>
    public const string GamesAppId = "ilmenyx-jogos";
    public static string? ReadSelection() => Resolve(Environment.GetEnvironmentVariable(EnvironmentVariable), Environment.GetEnvironmentVariable(LegacyEnvironmentVariable));
    public static string? Resolve(string? current, string? legacy) => current ?? legacy;
    public static DisplayBackend Parse(string? value) => value switch
    {
        null or "" or "auto" => DisplayBackend.Auto,
        "x11" => DisplayBackend.X11,
        "wayland" => DisplayBackend.Wayland,
        _ => throw new ArgumentException(L.T("ILMENYX_DISPLAY_BACKEND deve ser auto, x11 ou wayland."))
    };
    /// <summary>
    /// What "auto" means for a session: X11 whenever DISPLAY exists (the decided default, also under XWayland); native Wayland when only
    /// WAYLAND_DISPLAY exists. Without this, a Wayland-only session (no XWayland) aborted with "XOpenDisplay failed" (seen 2026-11-06).
    /// </summary>
    public static DisplayBackend ForSession(DisplayBackend requested, string? display, string? waylandDisplay) =>
        requested == DisplayBackend.Auto && string.IsNullOrEmpty(display) && !string.IsNullOrEmpty(waylandDisplay) ? DisplayBackend.Wayland : requested;

    public static AppBuilder Configure(AppBuilder builder, DisplayBackend backend, string? appId = null)
    {
        if (OperatingSystem.IsLinux())
            backend = ForSession(backend, Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        if (backend != DisplayBackend.Auto && !OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException(L.T("Seleção explícita X11/Wayland está disponível somente no Linux."));
        builder = builder.UsePlatformDetect() // Also configures Skia and font services.
            .WithInterFont().With(new Avalonia.Media.FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" }); // brand typeface (MANUAL-ILMENYX), bundled (OFL-1.1)
        if (OperatingSystem.IsWindows()) return builder; // no X11/Wayland to configure
        builder = builder.With(new X11PlatformOptions { WmClass = appId ?? AppId })
            .With(new WaylandPlatformOptions { AppId = appId ?? AppId });
        return backend switch
        {
            DisplayBackend.Auto => builder,
            DisplayBackend.X11 => builder.UseX11(),
            DisplayBackend.Wayland => builder.UseWayland(),
            _ => throw new ArgumentOutOfRangeException(nameof(backend))
        };
    }
}
