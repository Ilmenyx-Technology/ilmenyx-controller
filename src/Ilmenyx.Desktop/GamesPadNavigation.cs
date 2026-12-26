// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>
/// Moves around the games window with a pad (see <see cref="GamepadNavigator"/> for the mapping): read-only evdev on the connected pads, never a grab, and only while the
/// window is the active one on the Jogos page and no game opened by Ilmenyx is running (then the pad belongs to the game, its emulation and the Guide hotkeys).
/// Everything goes through <see cref="ControllersServices"/>, so fixtures never open a device.
/// </summary>
public sealed class GamesPadNavigation : IDisposable
{
    private readonly ControllersServices svc;
    private readonly Func<LauncherPage> page; private readonly GamesWindow window;
    private readonly CancellationTokenSource cts;
    private readonly Dictionary<string, (CancellationTokenSource Cts, GamepadNavigator Nav, Task Task)> readers = [];
    private readonly object gate = new();
    private DispatcherTimer? timer; private int steps; private bool syncing;
    /// <summary>Pads being read right now (for fixtures).</summary>
    public int ActiveReaders { get { lock (gate) return readers.Count; } }
    /// <summary>Test seam: whether navigation is wanted now (default: window active, no game of ours running, not in the controller tester).</summary>
    public Func<bool>? WantedNow { get; set; }

    public GamesPadNavigation(ControllersServices svc, Func<LauncherPage> page, GamesWindow window, CancellationToken life)
    {
        this.svc = svc; this.page = page; this.window = window; cts = CancellationTokenSource.CreateLinkedTokenSource(life);
    }

    public void Start()
    {
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) => Step());
        timer.Start();
    }

    public void Dispose() { timer?.Stop(); cts.Cancel(); StopAll(); }

    private ConfirmDialog? OpenConfirm() => (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.OfType<ConfirmDialog>().FirstOrDefault(w => w.IsVisible);

    private bool Wanted() => WantedNow?.Invoke() ?? (!RunningGames.Any && !ControllersPage.HotkeysSuppressed && (OpenConfirm() is not null || window.IsActive));

    private void StopAll() { lock (gate) { foreach (var r in readers.Values) r.Cts.Cancel(); readers.Clear(); } }

    private void Step()
    {
        if (!Wanted()) { if (ActiveReaders > 0) StopAll(); steps = 0; return; }
        if (steps++ % 50 == 0) _ = SyncAsync(); // about every 3 s: pads come and go
        List<PadNav> actions = [];
        lock (gate) foreach (var r in readers.Values) actions.AddRange(r.Nav.Tick(Environment.TickCount64));
        foreach (var a in actions) Apply(a);
    }

    private async Task SyncAsync()
    {
        if (syncing) return;
        syncing = true;
        try
        {
            IReadOnlyList<GamepadInfo> pads;
            try { pads = await Task.Run(svc.Enumerate); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            Dispatcher.UIThread.Post(() => { if (pads.All(p => p.Family != window.PadFamily)) window.SetPadFamily(pads.Count > 0 ? pads[0].Family : null); });
            lock (gate)
            {
                foreach (var (id, r) in readers.ToArray()) if (r.Task.IsCompleted || pads.All(p => p.Id != id)) { r.Cts.Cancel(); readers.Remove(id); }
                foreach (var g in pads.Where(p => !readers.ContainsKey(p.Id)))
                {
                    var c = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); var nav = new GamepadNavigator();
                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            await svc.Read(g, s =>
                            {
                                List<PadNav> actions; lock (gate) actions = nav.Feed(s, Environment.TickCount64).ToList();
                                foreach (var a in actions) Dispatcher.UIThread.Post(() => { window.SetPadFamily(g.Family); Apply(a); }); // the hints follow the pad in use
                            }, c.Token);
                        }
                        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
                    });
                    readers[g.Id] = (c, nav, task);
                }
            }
        }
        finally { syncing = false; }
    }

    /// <summary>One action: it answers an open confirmation (Ⓐ yes, Ⓑ no) or goes to the games page.</summary>
    public void Apply(PadNav a)
    {
        if (!Wanted()) return;
        if (OpenConfirm() is { } dialog) { if (a == PadNav.Activate) dialog.Answer(true); else if (a == PadNav.Back) dialog.Answer(false); return; }
        window.PadAction(a);
    }
}
