// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;

namespace Ilmenyx.Platform.Windows;

/// <summary>The main volume of Windows (Core Audio), of whatever output is the default at that moment.</summary>
public static class WindowsVolume
{
    /// <summary>Null when there is no sound output.</summary>
    public static (int Percent, bool Muted)? Read()
    {
        (int, bool)? found = null;
        Use(v => { Marshal.ThrowExceptionForHR(v.GetMasterVolumeLevelScalar(out float level)); Marshal.ThrowExceptionForHR(v.GetMute(out int muted)); found = ((int)Math.Round(level * 100), muted != 0); });
        return found;
    }

    /// <summary>Also takes the sound out of mute, as the volume keys do.</summary>
    public static void Set(int percent) => Use(v => { v.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, 0); if (percent > 0) v.SetMute(0, 0); });

    private static void Use(Action<IAudioEndpointVolume> act)
    {
        if (!OperatingSystem.IsWindows()) return;
        object? enumerator = null, endpoint = null; IMMDevice? device = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device) != 0 || device is null) return;
            var id = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref id, 1 /* CLSCTX_INPROC_SERVER */, 0, out endpoint) == 0 && endpoint is IAudioEndpointVolume volume) act(volume);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { } // the output went away in the middle
        finally { foreach (var o in new[] { endpoint, device, enumerator }) if (o is not null) Marshal.ReleaseComObject(o); }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume // the order is the vtable's
    {
        [PreserveSig] int RegisterControlChangeNotify(nint notify);
        [PreserveSig] int UnregisterControlChangeNotify(nint notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, nint context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, nint context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, nint context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, nint context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute(int muted, nint context);
        [PreserveSig] int GetMute(out int muted);
    }
}
