// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia.Controls;
using Avalonia.Threading;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>
/// What runs while Ilmenyx is open (window or tray), with no page needed: the low-battery watcher (a sysfs read every 60 s, only pads that are connected) and the
/// optional controller hotkey (read-only evdev on the connected pads, only while the preference is on, never a grab). Both read the preferences again at every step,
/// so turning them on or off in the Controles page takes effect within seconds. Everything goes through <see cref="ControllersServices"/>, so fixtures never open a device.
/// </summary>
public sealed class ControllerBackground : IDisposable
{
    public static readonly TimeSpan BatteryEvery = TimeSpan.FromSeconds(60);
    private readonly ControllersServices svc;
    private readonly Func<LauncherPage?> launcher; private readonly Func<Window?> window; private readonly Action bringFront;
    private readonly CancellationTokenSource cts;
    private readonly BatteryAlertTracker tracker = new();
    private readonly Dictionary<string, (CancellationTokenSource Cts, HotkeyDetector Detector, Task Task)> readers = [];
    private HotkeyMode readersMode;
    private long lastFire = long.MinValue / 2; private bool busy;
    private GamePanelWindow? panel;
    /// <summary>What "Ir para o modo sofá" does in the panel over the game; null hides that line.</summary>
    public Action? GoSofa { get; set; }
    /// <summary>Raised for each low-battery alert (pad name, percent) before it is shown; tests listen here.</summary>
    public event Action<string, int>? LowBattery;
    public event Action? HotkeyAccepted;
    /// <summary>How an alert reaches the user and the accepted-hotkey sound; settable so UI fixtures never notify or play anything.</summary>
    public Func<string, int, CancellationToken, Task> Notifier { get; set; } = NotifyLowBatteryAsync;
    public Func<CancellationToken, Task> PlaySound { get; set; } = ct => { if (OperatingSystem.IsWindows()) return ToastSound.PlayAsync(ct); string dir = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d && Path.IsPathRooted(d) ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share"); return ConfirmSound.PlayAsync(Path.Combine(dir, "ilmenyx"), ct); };

    public ControllerBackground(ControllersServices svc, Func<LauncherPage?> launcher, Func<Window?> window, Action bringFront, CancellationToken life)
    {
        this.svc = svc; this.launcher = launcher; this.window = window; this.bringFront = bringFront; cts = CancellationTokenSource.CreateLinkedTokenSource(life);
    }

    public void Start()
    {
        _ = Task.Run(() => BatteryLoopAsync(cts.Token));
        _ = Task.Run(() => HotkeyLoopAsync(cts.Token));
    }

    public void Dispose() { cts.Cancel(); foreach (var r in readers.Values) r.Cts.Cancel(); readers.Clear(); }

    // ---- battery ----------------------------------------------------------------------------------------------------------------------------------

    private async Task BatteryLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct); // not at the very start: the first read can wait for the window to settle
                await CheckBatteryAsync(ct);
                await Task.Delay(BatteryEvery - TimeSpan.FromSeconds(5), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>One watcher step: reads the connected pads' batteries and alerts for each threshold just crossed. Returns the alerts (for tests).</summary>
    public async Task<IReadOnlyList<(string Name, int Percent)>> CheckBatteryAsync(CancellationToken ct)
    {
        var alerts = new List<(string, int)>();
        if (!svc.LoadPrefs().BatteryAlerts) return alerts;
        List<(GamepadInfo Pad, GamepadBattery? Battery)> facts;
        try { facts = svc.Enumerate().Select(g => (g, svc.Battery(g))).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return alerts; }
        var ids = facts.Select(f => f.Pad.Id).ToHashSet();
        foreach (var f in facts)
            if (tracker.Feed(f.Pad.Id, f.Battery?.Percent, f.Battery?.Status) is not null && f.Battery?.Percent is { } p) alerts.Add((f.Pad.Name, p));
        foreach (var (name, p) in alerts) { LowBattery?.Invoke(name, p); await Notifier(name, p, ct); }
        return alerts;
    }

    /// <summary>In a game opened by Ilmenyx: the console-style toast (the system notification when no toast can be drawn here, e.g. native Wayland); otherwise the system notification.</summary>
    private static async Task NotifyLowBatteryAsync(string name, int percent, CancellationToken ct)
    {
        string title = L.T("Bateria do controle fraca");
        bool inGame = RunningGames.Any || OperatingSystem.IsWindows(); // Windows: always Ilmenyx's own toast, never the system one
        if (inGame && await Dispatcher.UIThread.InvokeAsync(() => AchievementToast.TryShowBattery(title, $"{name} · {percent}%", percent, () => _ = ToastSound.PlayAsync(ct)))) return;
        if (inGame) _ = ToastSound.PlayAsync(ct);
        await DesktopNotification.SendAsync(title, L.T($"{name} está com {percent}%. Conecte o cabo para carregar."), ct, urgent: inGame);
    }

    // ---- hotkey -----------------------------------------------------------------------------------------------------------------------------------

    private async Task HotkeyLoopAsync(CancellationToken ct)
    {
        try
        {
            for (int i = 0; !ct.IsCancellationRequested; i++)
            {
                if (i % 12 == 0) Sync();
                foreach (var (id, r) in readers.ToArray()) if (r.Detector.Tick(Environment.TickCount64)) _ = OnHotkeyAsync(id, ct);
                await Task.Delay(250, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Starts or stops the per-pad readers to match the preference and the connected pads (called every ~3 s).</summary>
    public void Sync()
    {
        var mode = svc.LoadPrefs().Hotkey;
        if (mode != readersMode) { foreach (var r in readers.Values) r.Cts.Cancel(); readers.Clear(); readersMode = mode; }
        if (mode == HotkeyMode.Off) return;
        IReadOnlyList<GamepadInfo> pads;
        try { pads = svc.Enumerate(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var (id, r) in readers.ToArray()) if (r.Task.IsCompleted || pads.All(p => p.Id != id)) { r.Cts.Cancel(); readers.Remove(id); }
        foreach (var g in pads.Where(p => !readers.ContainsKey(p.Id)))
        {
            var c = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); var det = new HotkeyDetector(mode);
            var task = Task.Run(async () =>
            {
                try { await svc.Read(g, s => { if (det.Feed(s.Buttons, Environment.TickCount64)) _ = OnHotkeyAsync(g.Id, c.Token); }, c.Token); }
                catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
            });
            readers[g.Id] = (c, det, task);
        }
    }

    private async Task OnHotkeyAsync(string padId, CancellationToken ct)
    {
        long now = Environment.TickCount64;
        if (ControllersPage.HotkeysSuppressed || busy || now - lastFire < (GamePanelWindow.IsOpen ? 500 : 2000)) return; // debounce; ignored while Testar is open
        busy = true; lastFire = now;
        try
        {
            HotkeyAccepted?.Invoke();
            _ = PlaySound(ct);
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (OperatingSystem.IsWindows())
                {
                    if (panel is { } open) { open.Close(); return; }
                    if (launcher() is { } p && p.PanelInfo() is { } info) { await OpenPanelAsync(p, info, padId); return; }
                }
                bringFront();
                if (launcher() is { RunningGameName: { } name } page && window() is { } w && await AskCloseAsync(w, name)) await page.CloseRunningGameAsync();
            });
        }
        finally { busy = false; lastFire = Environment.TickCount64; }
    }

    /// <summary>The panel over the game. It opens with what is known at once; the battery and the achievements join when they have been read.</summary>
    private async Task OpenPanelAsync(LauncherPage page, GamePanelInfo info, string padId)
    {
        var window = page.PanelGameWindowAsync(info.Game);
        var pad = await Task.Run(() => { try { return svc.Enumerate().FirstOrDefault(g => g.Id == padId); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } });
        nint game = await window;
        if (cts.IsCancellationRequested) return;
        var w = panel = new GamePanelWindow(info, svc, pad, page.CloseRunningGameAsync, bringFront, GoSofa);
        w.Closed += (_, _) => panel = null;
        w.OpenOver(game, cts.Token);
        _ = Battery(); _ = Unlocks();
        async Task Battery() { if (pad is not null && await Task.Run(() => svc.Battery(pad)) is { Percent: { } percent }) w.SetBattery(percent); }
        async Task Unlocks() { if (await page.PanelAchievementsAsync(info.Game, cts.Token) is { } view) w.SetAchievements(view); }
    }

    public static ConfirmDialog CloseGameDialog(string game) => new(L.T("Fechar o jogo?"),
        L.T($"Fechar {game}? O progresso que não foi salvo no jogo pode ser perdido.") + "\n\n" + L.T("No controle: A confirma, B cancela (PlayStation: ✕ e ○)."), L.T("Fechar jogo"), L.T("Cancelar"), front: true);

    /// <summary>"Fechar o jogo?" in front of everything, answered with the pad (South confirms, East cancels, after the buttons were released once) or with the keyboard and mouse.</summary>
    private async Task<bool> AskCloseAsync(Window owner, string game)
    {
        var dialog = CloseGameDialog(game);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        try
        {
            foreach (var g in svc.Enumerate())
            {
                bool released = false, southWas = false, eastWas = false;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await svc.Read(g, s =>
                        {
                            bool south = s.Buttons.Contains(GamepadButtons.South), east = s.Buttons.Contains(GamepadButtons.East);
                            if (!released) { released = !south && !east; southWas = south; eastWas = east; return; } // buttons held when it opened do not count
                            if (south && !southWas) Dispatcher.UIThread.Post(() => dialog.Answer(true)); else if (east && !eastWas) Dispatcher.UIThread.Post(() => dialog.Answer(false));
                            southWas = south; eastWas = east;
                        }, stop.Token);
                    }
                    catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }
                });
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { return await dialog.ShowDialog<bool?>(owner) == true; } finally { stop.Cancel(); }
    }
}
