// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

/// <summary>The sound that goes with an Ilmenyx toast: the desktop's "complete" sound on Linux, Ilmenyx's own short tone (synthesised in memory, no asset) on Windows.</summary>
internal static class ToastSound
{
    private static readonly Lazy<byte[]> Tone = new(ConfirmSound.Wav);

    public static Task PlayAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows()) return DesktopNotification.PlaySoundAsync(ct);
        WindowsSound.Play(Tone.Value);
        return Task.CompletedTask;
    }
}
