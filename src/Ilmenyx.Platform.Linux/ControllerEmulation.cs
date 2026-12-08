// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Linux;

public enum EmulationStatus { Active, NoPads, NoUinputAccess, Failed }

/// <summary>One running virtual pad (disposing destroys it and gives the real pad back).</summary>
public interface IEmulatedPad : IAsyncDisposable { }

/// <summary>Result of <see cref="ControllerEmulation.StartAsync"/>: dispose it when the game closes. Cancelling the token given to StartAsync disposes it too.</summary>
public sealed class EmulationHandle : IAsyncDisposable
{
    private readonly List<IEmulatedPad> pads; private CancellationTokenRegistration reg; private int disposed;
    public EmulationStatus Status { get; }
    public string Reason { get; }
    public IReadOnlyList<GamepadInfo> Emulated { get; }
    internal EmulationHandle(EmulationStatus status, string reason, IReadOnlyList<GamepadInfo> emulated, List<IEmulatedPad> pads) { Status = status; Reason = reason; Emulated = emulated; this.pads = pads; }
    internal void Bind(CancellationToken ct) { if (pads.Count > 0) reg = ct.Register(() => _ = DisposeAsync().AsTask()); }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await reg.DisposeAsync();
        foreach (var p in pads) { try { await p.DisposeAsync(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } }
        ControllerEmulation.Unregister(this);
    }
}

/// <summary>
/// Starts a virtual pad for every connected pad that needs it (non-Xbox pads when emulating, any pad when corrections are active), only on request (the launcher, while a game it opened runs). Seams are injected so tests
/// never touch /dev.
/// </summary>
public sealed class ControllerEmulation(Func<IReadOnlyList<GamepadInfo>> enumerate, Func<bool> hasAccess, Func<GamepadInfo, EmulationIdentity, ControllerCorrections, IEmulatedPad> open, Func<GamepadInfo, KeyboardMouseConfig, IEmulatedPad>? openKeyboardMouse = null)
{
    private static readonly List<EmulationHandle> ActiveHandles = [];
    /// <summary>Names of the real pads being emulated right now (any game).</summary>
    public static IReadOnlyList<string> ActivePads { get { lock (ActiveHandles) return ActiveHandles.SelectMany(h => h.Emulated.Select(g => g.Name)).ToList(); } }
    internal static void Unregister(EmulationHandle h) { lock (ActiveHandles) ActiveHandles.Remove(h); }

    public static ControllerEmulation Real()
    {
        if (!OperatingSystem.IsLinux()) return new(() => [], () => false, (_, _, _) => throw new IOException());
        var fs = new GamepadFs();
        return new(() => LinuxGamepads.EnumerateNamed(fs), UinputGamepad.HasAccess, (g, id, c) => UinputGamepad.Open(g, id, c), UinputKeyboardMouse.Open);
    }

    public bool HasAccess() => hasAccess();

    /// <summary>The connected pads that would be emulated (every one that is not already an Xbox pad).</summary>
    public IReadOnlyList<GamepadInfo> Candidates() => enumerate().Where(g => g.Family != GamepadFamily.Xbox).ToList();

    public async Task<EmulationHandle> StartAsync(string? emulateAs, ControllerCorrections? corrections, CancellationToken ct)
    {
        var c = corrections ?? ControllerCorrections.None;
        if (!string.IsNullOrEmpty(emulateAs) && ControllerEmulationModel.Identity(emulateAs) is null || !ControllerEmulationModel.ShouldRun(emulateAs, c)) return Done(EmulationStatus.Failed, L.T("Opção de emulação desconhecida."));
        var all = await Task.Run(enumerate, ct);
        var plan = ControllerEmulationModel.Plan(all, emulateAs, c);
        if (plan.Count == 0) return Done(EmulationStatus.NoPads, all.Count == 0 ? L.T("Nenhum controle conectado.") : L.T("Nenhum dos controles conectados precisa de emulação ou de correção."));
        if (!await Task.Run(hasAccess, ct)) return Done(EmulationStatus.NoUinputAccess, L.T("Sem permissão para criar controles virtuais (/dev/uinput)."));
        var opened = new List<IEmulatedPad>();
        try { foreach (var (g, id) in plan) opened.Add(await Task.Run(() => open(g, id, c), ct)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            foreach (var p in opened) await p.DisposeAsync();
            if (e is OperationCanceledException) throw;
            return Done(EmulationStatus.Failed, e.Message);
        }
        var pads = plan.Select(t => t.Pad).ToList();
        var reason = string.Join("; ", plan.Select(t => t.Identity.Id == "original" ? L.T($"{t.Pad.Name} com as correções de botões e analógicos") : L.T($"{t.Pad.Name} aparece para o jogo como {t.Identity.Label}")));
        var handle = new EmulationHandle(EmulationStatus.Active, reason, pads, opened);
        lock (ActiveHandles) ActiveHandles.Add(handle);
        handle.Bind(ct);
        return handle;
    }

    /// <summary>
    /// "Controller as keyboard and mouse": every connected pad is grabbed and drives one virtual keyboard+mouse. Same lifecycle as <see cref="StartAsync"/>
    /// (dispose when the game closes; cancelling <paramref name="ct"/> disposes too). Wins over the Xbox emulation for the game that asks for it.
    /// </summary>
    public async Task<EmulationHandle> StartKeyboardMouseAsync(KeyboardMouseConfig config, CancellationToken ct)
    {
        var all = await Task.Run(enumerate, ct);
        if (all.Count == 0) return Done(EmulationStatus.NoPads, L.T("Nenhum controle conectado."));
        if (openKeyboardMouse is null || !await Task.Run(hasAccess, ct)) return Done(EmulationStatus.NoUinputAccess, L.T("Sem permissão para criar controles virtuais (/dev/uinput)."));
        var opened = new List<IEmulatedPad>();
        try { foreach (var g in all) opened.Add(await Task.Run(() => openKeyboardMouse(g, config), ct)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            foreach (var p in opened) await p.DisposeAsync();
            if (e is OperationCanceledException) throw;
            return Done(EmulationStatus.Failed, e.Message);
        }
        var handle = new EmulationHandle(EmulationStatus.Active, string.Join("; ", all.Select(g => L.T($"{g.Name} age como teclado e mouse"))), all, opened);
        lock (ActiveHandles) ActiveHandles.Add(handle);
        handle.Bind(ct);
        return handle;
    }

    private static EmulationHandle Done(EmulationStatus status, string reason) => new(status, reason, [], []);
}
