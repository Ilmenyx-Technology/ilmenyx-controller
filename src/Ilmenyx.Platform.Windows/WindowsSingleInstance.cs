// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.IO.Pipes;

namespace Ilmenyx.Platform.Windows;

/// <summary>
/// One Ilmenyx Controller window per user on Windows: a second launch asks the running copy to show itself (optionally with one short
/// text line, e.g. "play this game") and exits. Same shape as the Linux SingleInstance, with a named mutex and a named pipe.
/// </summary>
public static class WindowsSingleInstance
{
    public const int MaxMessage = 4096;
    public static string PipeName(string name = "") => "ilmenyx-controller" + name;

    /// <summary>True when another copy answered (it now shows its window): the caller should exit.</summary>
    public static bool TryHandOff(string name = "", string message = "")
    {
        try
        {
            if (!Mutex.TryOpenExisting(@"Local\" + PipeName(name), out var running)) return false; // no other copy: open at once
            running.Dispose();
            using var client = new NamedPipeClientStream(".", PipeName(name), PipeDirection.Out);
            client.Connect(5000); // it exists, but a busy PC may delay its answer; giving up early opened a second window
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(message);
            if (bytes.Length is > 0 and <= MaxMessage) client.Write(bytes);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Starts answering second launches; <paramref name="shown"/> runs (on a pool thread) with the text the other copy sent ("" when none). Failing to listen only disables the guard.</summary>
    public static void Listen(string name, Action<string> shown, CancellationToken ct)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, @"Local\" + PipeName(name));
            _ = Task.Run(async () =>
            {
                using var held = mutex;
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        await using var server = new NamedPipeServerStream(PipeName(name), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                        await server.WaitForConnectionAsync(ct);
                        shown(await ReadAsync(server, ct));
                    }
                }
                catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
            }, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { mutex?.Dispose(); }
    }

    private static async Task<string> ReadAsync(Stream peer, CancellationToken ct)
    {
        var buffer = new byte[MaxMessage]; int total = 0;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(2));
        try { int n; while (total < buffer.Length && (n = await peer.ReadAsync(buffer.AsMemory(total), limit.Token)) > 0) total += n; }
        catch (Exception e) when (e is OperationCanceledException or IOException) { if (ct.IsCancellationRequested) throw; }
        return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
    }
}
