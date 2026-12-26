// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ilmenyx.Core;
using Ilmenyx.Desktop;
using Ilmenyx.Platform.Linux;
using Ilmenyx.Platform.Windows;
using Ilmenyx.TestSupport;
using B = Ilmenyx.Core.GamepadButtons;

/// <summary>
/// The real games window with the real Windows pad code over simulated devices: only the bytes are made up (tools/Ilmenyx.TestSupport/FakePads.cs).
/// "--pads ps4,xbox" is a loop to look at; "--check" goes through every control of every pad by itself and exits 0 or 1. Settings and cache are temporary, there is no network and no game is started.
/// </summary>
internal static class Program
{
    internal static bool Check;
    internal static string[] Keys = SimPad.AllKeys;
    internal static string Folder = "";
    internal static int Failures;

    [STAThread]
    public static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--check") Check = true;
            else if (args[i] == "--pads" && i + 1 < args.Length) Keys = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            else { Console.Error.WriteLine("Usage: Ilmenyx.PadSim [--check] [--pads " + string.Join(",", SimPad.AllKeys) + ",ps5bt,switchbt]"); return 2; }
        try { foreach (var k in Keys) SimPad.Create(k); } catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
        Folder = Directory.CreateTempSubdirectory("ilmenyx-padsim-").FullName;
        IlmenyxPaths.Override = Folder;
        Environment.SetEnvironmentVariable("ILMENYX_NO_ONBOARDING", "1"); // no real background readers
        HttpClient.DefaultProxy = new WebProxy("http://127.0.0.1:9"); // nothing listens there: any request a page tries fails at once
        try { return DesktopBackend.Configure(AppBuilder.Configure<PadSimApp>(), DesktopBackend.Parse(DesktopBackend.ReadSelection())).StartWithClassicDesktopLifetime([]); }
        finally { try { Directory.Delete(Folder, true); } catch (IOException) { } }
    }
}

internal sealed class FixtureLibrary : IGameLibrary
{
    public Task<IReadOnlyList<LibGame>> ScanAsync(IEnumerable<CustomGame> custom, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LibGame>>([.. Enumerable.Range(1, 5).Select(i => new LibGame("Steam", (900000000 + i).ToString(), $"Simulated game {i}", Program.Folder))]);
    public IReadOnlyList<string> SteamRoots() => [];
}

public sealed class PadSimApp : Application
{
    private readonly SimPad[] sims = Program.Keys.Distinct().Select(SimPad.Create).ToArray();
    private WindowsGamepads pads = null!; private ControllersServices services = null!; private GamesWindow window = null!; private ControllersPage? controllers;

    public override void Initialize() { Styles.Add(IlmenyxTheme.Create()); RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; }

    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!; desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        pads = new WindowsGamepads(new FakePadSource(sims)); services = ControllersServices.Windows(pads);
        window = new GamesWindow((owner, ct) => new LauncherPage(new FixtureLibrary(), new SteamInfo(Program.Folder, Path.Combine(Program.Folder, "noproc"), () => null, () => false), IlmenyxSettings.DefaultPath(),
            (_, _, _, status, _, _) => { status("PadSim never starts a game."); return Task.FromResult<FpsSession?>(null); }, owner, "AMD", false, ct, LauncherLayout.Showcase)
            {
                PadsConnected = () => pads.Enumerate().Count > 0, IsRunning = (_, _, _) => Task.FromResult(false), FetchArt = (_, _) => Task.FromResult<string?>(null),
                SupportFinder = new ControllerSupportFinder((_, _) => Task.FromResult((StoreControllerSupport.Full, true)), (_, _) => Task.FromResult((StoreControllerSupport.Unknown, true))),
                FindSteamId = (_, _) => Task.FromResult<(string, string)?>(null), SuggestSteamId = (_, _, _) => Task.FromResult<IReadOnlyList<(string, string)>>([]), UmuProton = () => null, WaylandSession = () => false,
            },
            achievements: ct => new AchievementsPage(_ => Task.FromResult<IReadOnlyList<AchievementSource>>([]), (_, _) => throw new InvalidOperationException("no sources"), (_, _, _) => Task.FromResult<string?>(null), ct),
            controllers: ct => controllers = new ControllersPage(services, ct), padServices: services);
        if (Program.Check) { window.ShowInTaskbar = false; window.ShowActivated = false; window.WindowStartupLocation = WindowStartupLocation.Manual; window.Position = new PixelPoint(-20000, -20000); }
        desktop.MainWindow = window;
        window.Closed += (_, _) => { if (!Program.Check) desktop.Shutdown(0); };
        window.Opened += async (_, _) =>
        {
            if (!Program.Check) { window.Select("controllers"); await LoopAsync(); return; }
            var clock = Stopwatch.StartNew();
            try { await CheckAllAsync(); } catch (Exception e) { Program.Failures++; Console.WriteLine("FAIL unexpected: " + e); }
            Console.WriteLine($"{(Program.Failures == 0 ? "PASS" : "FAIL")} {sims.Length} pads, {Program.Failures} failures, {clock.Elapsed.TotalSeconds:0} s");
            window.Close(); desktop.Shutdown(Program.Failures == 0 ? 0 : 1);
        };
        base.OnFrameworkInitializationCompleted();
    }

    private static readonly string[] AllButtons = [B.South, B.East, B.West, B.North, B.L1, B.R1, B.L2, B.R2, B.Select, B.Start, B.L3, B.R3, B.Guide, B.DPadUp, B.DPadDown, B.DPadLeft, B.DPadRight];

    /// <summary>One control held as on a real pad: pulling a trigger moves its axis, not only its button.</summary>
    private static PadPose Hold(string b) => b == B.L2 ? new(Lt: 1) : b == B.R2 ? new(Rt: 1) : new(Buttons: [b]);

    // ---- interactive ----

    /// <summary>On Controles every pad plays the whole script; on the other pages the first pad only walks with the D-pad, so it never opens or starts anything by itself.</summary>
    private async Task LoopAsync()
    {
        Console.WriteLine("Pads: " + string.Join(", ", sims.Select(s => s.Key)) + ". Close the window to end.");
        string[] walk = [B.DPadRight, B.DPadRight, B.DPadDown, B.DPadLeft, B.DPadUp];
        for (int i = 0; window.IsVisible; i++)
        {
            if (window.CurrentTab != "controllers") { sims[0].Pose = new(Buttons: [walk[i % walk.Length]]); await Task.Delay(120); sims[0].Pose = new(); await Task.Delay(700); continue; }
            foreach (var b in AllButtons) { foreach (var s in sims) s.Pose = Hold(b); await Task.Delay(220); }
            for (double a = 0; a <= 1; a += 0.02) // sticks in circles, triggers up and down, a finger across the touchpad
            {
                double t = a * 2 * Math.PI, pull = Math.Sin(a * Math.PI);
                foreach (var s in sims) s.Pose = new(Math.Cos(t), Math.Sin(t), Math.Cos(-t), Math.Sin(-t), pull, 1 - pull, Finger: (a, 0.5), PadClick: a > 0.8);
                await Task.Delay(40);
            }
            foreach (var s in sims) s.Pose = new();
            await Task.Delay(600);
        }
    }

    // ---- check ----

    private sealed class Failed(string what) : Exception(what);
    private static async Task Until(Func<bool> ok, string what, int ms = 4000)
    {
        long end = Environment.TickCount64 + ms;
        while (!ok()) { if (Environment.TickCount64 > end) throw new Failed(what); await Task.Delay(8); }
    }
    private static void Must(bool ok, string what) { if (!ok) throw new Failed(what); }
    private T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name) ?? throw new Failed("no control named " + name);
    private string Focused => (window.FocusManager?.GetFocusedElement() as Control)?.Name ?? "(nothing)";

    private async Task CheckAllAsync()
    {
        foreach (var s in sims) s.Connected = false;
        bool wanted = false; window.PadNavigation!.WantedNow = () => wanted;
        await Until(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Name?.StartsWith("LGame_") == true) == 5, "the simulated library did not load");
        foreach (var sim in sims)
        {
            async Task Step(string name, Func<Task<string>> run)
            {
                try { Console.WriteLine($"PASS {sim.Key,-8} {name}: {await run()}"); }
                catch (Failed e) { Program.Failures++; Console.WriteLine($"FAIL {sim.Key,-8} {name}: {e.Message}"); }
                sim.Pose = new();
            }
            sim.Connected = true; sim.Pose = new();
            await Step("page", () => PageAsync(sim));
            await Step("unplug", () => UnplugAsync(sim));
            window.Select("launcher"); wanted = true;
            await Step("navigation", () => NavigationAsync(sim));
            wanted = false;
            await Step("background", () => BackgroundAsync(sim));
            sim.Connected = false;
        }
    }

    private ControllerDrawing Drawing => controllers!.Drawing;
    private async Task ShowPageAsync(SimPad sim)
    {
        window.Select("launcher"); window.Select("controllers"); // hiding and showing the page looks for pads at once
        await Until(() => controllers?.Selected is { } g && pads.Enumerate() is [{ } only] && only.Id == g.Id && Drawing.Lit.Count == 0 && window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "CtrlPressed" && t.IsEffectivelyVisible), "the page did not list the pad");
    }

    private async Task<string> PageAsync(SimPad sim)
    {
        await ShowPageAsync(sim);
        foreach (var b in AllButtons)
        {
            sim.Pose = Hold(b); await Until(() => Drawing.Lit.SetEquals([b]), $"{b} did not light up alone, lit: {string.Join(",", Drawing.Lit)}", 1500);
            sim.Pose = new(); await Until(() => Drawing.Lit.Count == 0, b + " stayed lit after release", 1500);
        }
        foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            static bool Near((double X, double Y) p, int x, int y) => Math.Abs(p.X - x) < 0.02 && Math.Abs(p.Y - y) < 0.02;
            sim.Pose = new(Lx: x, Ly: y); await Until(() => Near(Drawing.Left, x, y) && Near(Drawing.Right, 0, 0), $"left stick at {x},{y} shows {Drawing.Left}", 1500);
            sim.Pose = new(Rx: x, Ry: y); await Until(() => Near(Drawing.Right, x, y) && Near(Drawing.Left, 0, 0), $"right stick at {x},{y} shows {Drawing.Right}", 1500);
        }
        foreach (double v in sim.AnalogTriggers ? new[] { 0.4, 1 } : [1])
        {
            string text = $"{(int)Math.Round(v * 100)}%";
            sim.Pose = new(Lt: v); await Until(() => Find<TextBlock>("CtrlL2Value").Text == text && Find<TextBlock>("CtrlR2Value").Text == "0%", $"left trigger at {text} shows {Find<TextBlock>("CtrlL2Value").Text}", 1500);
            sim.Pose = new(Rt: v); await Until(() => Find<TextBlock>("CtrlR2Value").Text == text && Find<TextBlock>("CtrlL2Value").Text == "0%", $"right trigger at {text} shows {Find<TextBlock>("CtrlR2Value").Text}", 1500);
        }
        Must(Drawing.HasTouchpad == sim.HasTouch, "touchpad shown: " + Drawing.HasTouchpad);
        if (sim.HasTouch)
        {
            sim.Pose = new(Finger: (0.25, 0.75), PadClick: true);
            await Until(() => Drawing.TouchClick && Drawing.Touches is [var p] && Math.Abs(p.X - 0.25) < 0.01 && Math.Abs(p.Y - 0.75) < 0.01, "the finger did not show on the touchpad", 1500);
        }
        Must(controllers!.MotionPillVisible == sim.HasTouch, "Movimento shown: " + controllers.MotionPillVisible);
        Must(!Find<Button>("CtrlPill_emulate").IsVisible || !OperatingSystem.IsWindows(), "Emular must be hidden on Windows");
        return $"\"{controllers.Selected!.Name}\", {AllButtons.Length} buttons, 2 sticks, triggers{(sim.HasTouch ? ", touchpad" : "")}";
    }

    private async Task<string> UnplugAsync(SimPad sim)
    {
        await ShowPageAsync(sim);
        string id = controllers!.Selected!.Id; int open = sim.Open;
        var clock = Stopwatch.StartNew(); sim.Connected = false;
        await Until(() => sim.Open == 0, "the reader did not end", 1000); long ended = clock.ElapsedMilliseconds;
        await Until(() => Find<Control>("CtrlEmpty").IsVisible, "the page kept the unplugged pad");
        sim.Connected = true; await Until(() => controllers.Selected?.Id == id, "the pad did not come back with the same id");
        sim.Pose = new(Buttons: [B.South]); await Until(() => Drawing.Lit.Contains(B.South), "no reading after reconnecting");
        return open > 0 ? $"reader ended in {ended} ms, came back with the same id" : "gone and back with the same id";
    }

    private async Task<string> NavigationAsync(SimPad sim)
    {
        async Task Press(params string[] b) { sim.Pose = new(Buttons: b); await Task.Delay(60); sim.Pose = new(); await Task.Delay(60); }
        await Until(() => window.PadNavigation!.ActiveReaders == 1, "navigation did not start reading"); await Task.Delay(250); // the first report is only the baseline
        await Until(() => window.PadHintsText.Length > 0 && window.PadHintsText.Contains("Abas"), "no button hints: " + window.PadHintsText);
        var covers = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("LGame_") == true).ToList();
        covers[0].Focus();
        await Press(B.DPadRight); await Until(() => Focused == covers[1].Name, "D-pad right: focus on " + Focused);
        await Press(B.DPadLeft); await Until(() => Focused == covers[0].Name, "D-pad left: focus on " + Focused);
        sim.Pose = new(Lx: 1); await Until(() => Focused == covers[1].Name, "left stick: focus on " + Focused); sim.Pose = new(); await Task.Delay(60);
        await Press(B.South); await Until(() => Focused == "BtnPlay", "A on a cover: focus on " + Focused);
        await Press(B.East); await Until(() => Focused.StartsWith("LGame_"), "B from Jogar: focus on " + Focused);
        Find<Button>("BtnGameSettings").Focus(); await Press(B.South); await Until(() => window.Page.HubOpen, "A did not open the game's page"); await Task.Delay(200);
        await Press(B.East); await Until(() => !window.Page.HubOpen, "B did not close the game's page"); await Task.Delay(100);
        await Press(B.R1); await Until(() => window.CurrentTab == "achievements", "RB: tab " + window.CurrentTab);
        await Press(B.L1); await Until(() => window.CurrentTab == "launcher", "LB: tab " + window.CurrentTab);
        await Until(() => window.Page.PadLedOn == true && window.GetVisualDescendants().OfType<Border>().Any(b => b.Name?.StartsWith("LBadge_") == true && b.IsVisible), "no controller icon on the covers");
        return "D-pad, stick, A opens, B goes back, LB/RB, controller icon on the covers";
    }

    private async Task<string> BackgroundAsync(SimPad sim)
    {
        var svc = services with { LoadPrefs = () => (true, HotkeyMode.GuideStart) };
        int fired = 0; var told = new List<int>();
        using var background = new ControllerBackground(svc, () => null, () => null, () => { }, CancellationToken.None) { Notifier = (_, p, _) => { told.Add(p); return Task.CompletedTask; }, PlaySound = _ => Task.CompletedTask };
        background.HotkeyAccepted += () => Interlocked.Increment(ref fired);
        background.Sync(); await Task.Delay(250);
        sim.Pose = new(Battery: 12, Buttons: [B.Guide]); await Task.Delay(60); sim.Pose = new(Battery: 12, Buttons: [B.Guide, B.Start]); await Until(() => fired == 1, "Guide + Start did not fire the hotkey", 1500);
        await Task.Run(() => background.CheckBatteryAsync(CancellationToken.None));
        Must(sim.HasBattery ? told is [15] : told.Count == 0, "battery alerts: " + string.Join(",", told));
        return told.Count > 0 ? "hotkey and low-battery alert (15%)" : "hotkey (this pad does not report its battery)";
    }
}
