// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text;

namespace Ilmenyx.Platform.Linux;

/// <summary>Short "accepted" beep for the controller hotkey: two rising tones synthesised here (no sound asset), written once to the data folder and played with the system player.</summary>
public static class ConfirmSound
{
    /// <summary>16-bit mono PCM WAV, 22.05 kHz, about 150 ms: 880 Hz then 1320 Hz with short fades (no clicks).</summary>
    public static byte[] Wav()
    {
        const int Rate = 22050, N = Rate * 150 / 1000;
        using var ms = new MemoryStream(); using var w = new BinaryWriter(ms, Encoding.ASCII, true);
        w.Write("RIFF"u8); w.Write(36 + N * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(N * 2);
        for (int i = 0; i < N; i++)
        {
            double t = i / (double)Rate, f = i < N / 2 ? 880 : 1320, fade = Math.Min(1, Math.Min(i, N - 1 - i) / 330.0);
            w.Write((short)(Math.Sin(2 * Math.PI * f * t) * 0.3 * short.MaxValue * fade));
        }
        w.Flush(); return ms.ToArray();
    }

    public static async Task PlayAsync(string dataDir, CancellationToken ct = default)
    {
        try
        {
            string file = Path.Combine(dataDir, "confirm.wav");
            if (!File.Exists(file)) { Directory.CreateDirectory(dataDir); File.WriteAllBytes(file, Wav()); }
            await DesktopNotification.PlayFileAsync(file, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
