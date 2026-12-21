// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ilmenyx.Platform.Windows;

/// <summary>Plays a WAV held in memory with winmm, without blocking and without a file.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsSound
{
    private const uint SndAsync = 0x1, SndNoDefault = 0x2, SndMemory = 0x4;
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] private static extern bool PlaySound(nint sound, nint module, uint flags);
    // winmm reads the buffer while it plays, after the call returns: unmanaged memory (a managed array could be moved), copied once per WAV and kept for the session.
    private static byte[]? source; private static nint buffer;

    public static bool Play(byte[] wav)
    {
        if (wav.Length < 44) return false;
        try
        {
            if (!ReferenceEquals(source, wav))
            {
                if (buffer != 0) { PlaySound(0, 0, 0); Marshal.FreeHGlobal(buffer); } // stop what plays before freeing its memory
                buffer = Marshal.AllocHGlobal(wav.Length); Marshal.Copy(wav, 0, buffer, wav.Length); source = wav;
            }
            return PlaySound(buffer, 0, SndMemory | SndAsync | SndNoDefault);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
