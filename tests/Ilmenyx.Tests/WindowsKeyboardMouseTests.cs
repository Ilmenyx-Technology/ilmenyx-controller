// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Diagnostics;
using System.Runtime.InteropServices;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;
using Ilmenyx.TestSupport;
using Xunit;
using static Ilmenyx.Core.GamepadButtons;

namespace Ilmenyx.Tests;

/// <summary>Controller as keyboard and mouse on Windows, over simulated pads and a recording sink: no key or mouse event ever reaches the system.</summary>
public class WindowsKeyboardMouseTests
{
    private static readonly ushort Space = KbmKeys.Code("Space"), E = KbmKeys.Code("E"), Q = KbmKeys.Code("Q");

    /// <summary>South = Space, East = E, L1 = Q, left stick = WASD, right stick = what the test asks for.</summary>
    private sealed class Rig : IInputSink, IAsyncDisposable
    {
        private readonly List<KbmEvent> log = [];
        private int checks;
        public volatile bool Front = true, Refuse, Fail;
        public int Checks => Volatile.Read(ref checks);
        public SimPad Sim { get; }
        public WindowsKeyboardMouse Kbm { get; }

        public Rig(string pad = "generic", string right = "", PadPose? pose = null)
        {
            Sim = SimPad.Create(pad); if (pose is not null) Sim.Pose = pose;
            var pads = new WindowsGamepads(new FakePadSource(Sim));
            var config = new KeyboardMouseConfig(StickBinding.Parse("wasd"), StickBinding.Parse(right), StickBinding.Off, new Dictionary<string, string> { [South] = "Space", [East] = "E", [L1] = "Q" });
            Kbm = WindowsKeyboardMouse.Start(pads, Assert.Single(pads.Enumerate()), config, () => { Interlocked.Increment(ref checks); return Front; }, this);
        }

        public bool Send(KbmEvent e)
        {
            if (Fail) { Fail = false; throw new InvalidOperationException("sink"); }
            if (Refuse) return false;
            lock (log) log.Add(e);
            return true;
        }

        public List<KbmEvent> Log { get { lock (log) return [.. log]; } }
        public int Count(ushort code, int value) => Log.Count(e => e == new KbmEvent(KbmEvent.Key, code, value));
        public void Press(params string[] buttons) => Sim.Pose = new(Buttons: buttons);

        /// <summary>Taps L1 until it comes out: from here on the pad is being read and its first state is behind.</summary>
        public async Task ReadyAsync()
        {
            int before = Count(Q, 1); var limit = Stopwatch.StartNew(); var pose = Sim.Pose;
            while (Count(Q, 1) == before)
            {
                Assert.True(limit.Elapsed < TimeSpan.FromSeconds(20), "the pad was never read");
                Sim.Pose = pose with { Buttons = [.. pose.Buttons, L1] }; await Task.Delay(40);
                Sim.Pose = pose; await Task.Delay(40);
            }
            await Until(() => Count(Q, 0) == Count(Q, 1));
        }

        public ValueTask DisposeAsync() => Kbm.DisposeAsync();
    }

    private static async Task Until(Func<bool> done)
    {
        var limit = Stopwatch.StartNew();
        while (!done()) { Assert.True(limit.Elapsed < TimeSpan.FromSeconds(20), "it did not happen in time"); await Task.Delay(5); }
    }

    // ---- conversion ----

    [Fact]
    public void Input_HasTheSizeWindowsExpects()
    {
        Assert.Equal(nint.Size == 8 ? 40 : 28, Marshal.SizeOf<WindowsKeyboardMouse.Input>());
        Assert.Equal(nint.Size, (int)Marshal.OffsetOf<WindowsKeyboardMouse.Input>("Data"));
        Assert.Equal(nint.Size == 8 ? 24 : 20, (int)Marshal.OffsetOf<WindowsKeyboardMouse.MouseData>("Extra"));
        Assert.Equal(nint.Size == 8 ? 16 : 12, (int)Marshal.OffsetOf<WindowsKeyboardMouse.KeyData>("Extra"));
    }

    [Fact]
    public void EveryKeyOfTheTable_HasItsOwnScanCode()
    {
        var extended = new Dictionary<string, int> { ["Home"] = 0x47, ["Up"] = 0x48, ["PageUp"] = 0x49, ["Left"] = 0x4B, ["Right"] = 0x4D, ["End"] = 0x4F, ["Down"] = 0x50, ["PageDown"] = 0x51, ["Insert"] = 0x52, ["Delete"] = 0x53 };
        var seen = new HashSet<(int, bool)>();
        foreach (var name in KbmKeys.Names.Where(n => !KbmKeys.IsMouseButton(n)))
        {
            var down = WindowsKeyboardMouse.ToInput(new(KbmEvent.Key, KbmKeys.Code(name), 1)); var up = WindowsKeyboardMouse.ToInput(new(KbmEvent.Key, KbmKeys.Code(name), 0));
            bool ext = extended.TryGetValue(name, out int scan);
            Assert.Equal((1u, (ushort)0, ext ? 9u : 8u), (down.Type, down.Data.Key.VirtualKey, down.Data.Key.Flags));
            Assert.Equal((1u, down.Data.Key.Scan, down.Data.Key.Flags | 2), (up.Type, up.Data.Key.Scan, up.Data.Key.Flags));
            Assert.Equal(ext ? scan : KbmKeys.Code(name), down.Data.Key.Scan);
            Assert.True(seen.Add((down.Data.Key.Scan, ext)), name);
        }
        Assert.Equal(KbmKeys.Names.Count - 3, seen.Count);
        // A few set 1 codes from the keyboard tables, so the check does not only repeat evdev.
        foreach (var (name, code) in new[] { ("Esc", 0x01), ("W", 0x11), ("Enter", 0x1C), ("Ctrl", 0x1D), ("A", 0x1E), ("Shift", 0x2A), ("Alt", 0x38), ("Space", 0x39), ("F1", 0x3B), ("F10", 0x44), ("F11", 0x57), ("F12", 0x58) })
            Assert.Equal(code, WindowsKeyboardMouse.ToInput(new(KbmEvent.Key, KbmKeys.Code(name), 1)).Data.Key.Scan);
    }

    [Fact]
    public void MouseButtonsMovesAndWheel()
    {
        static (uint Type, uint Flags, int X, int Y, int Data) M(ushort type, ushort code, int value) { var i = WindowsKeyboardMouse.ToInput(new(type, code, value)); return (i.Type, i.Data.Mouse.Flags, i.Data.Mouse.X, i.Data.Mouse.Y, i.Data.Mouse.Data); }
        foreach (var (name, down, up) in new[] { (KbmKeys.MouseLeft, 0x02u, 0x04u), (KbmKeys.MouseRight, 0x08u, 0x10u), (KbmKeys.MouseMiddle, 0x20u, 0x40u) })
        {
            Assert.Equal((0u, down, 0, 0, 0), M(KbmEvent.Key, KbmKeys.Code(name), 1));
            Assert.Equal((0u, up, 0, 0, 0), M(KbmEvent.Key, KbmKeys.Code(name), 0));
        }
        Assert.Equal((0u, 1u, -7, 0, 0), M(KbmEvent.Rel, KbmEvent.RelX, -7));
        Assert.Equal((0u, 1u, 0, 5, 0), M(KbmEvent.Rel, KbmEvent.RelY, 5));
        Assert.Equal((0u, 0x800u, 0, 0, 240), M(KbmEvent.Rel, KbmEvent.RelWheel, 2));
        Assert.Equal((0u, 0x800u, 0, 0, -120), M(KbmEvent.Rel, KbmEvent.RelWheel, -1));
    }

    // ---- running ----

    [Theory, InlineData("generic"), InlineData("xbox"), InlineData("ps4")]
    public async Task ButtonAndDiagonalStick_PressAndRelease(string pad)
    {
        await using var rig = new Rig(pad); await rig.ReadyAsync();
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 1);
        rig.Press(); await Until(() => rig.Count(Space, 0) == 1);
        ushort w = KbmKeys.Code("W"), d = KbmKeys.Code("D");
        rig.Sim.Pose = new(Lx: 0.8, Ly: -0.8); await Until(() => rig.Count(w, 1) == 1 && rig.Count(d, 1) == 1);
        rig.Sim.Pose = new(); await Until(() => rig.Count(w, 0) == 1 && rig.Count(d, 0) == 1);
        Assert.Equal(0, rig.Count(KbmKeys.Code("A"), 1) + rig.Count(KbmKeys.Code("S"), 1));
    }

    [Theory, InlineData("mouse:5", KbmEvent.RelX), InlineData("wheel", KbmEvent.RelWheel)]
    public async Task StickHeldStill_KeepsMoving_AndStopsOutOfFocus(string right, ushort code)
    {
        await using var rig = new Rig(right: right); await rig.ReadyAsync();
        rig.Sim.Pose = new(Rx: code == KbmEvent.RelX ? 1 : 0, Ry: code == KbmEvent.RelWheel ? -1 : 0); // this pad reports only once
        await Until(() => rig.Log.Count(e => e.Type == KbmEvent.Rel) >= 5);
        Assert.All(rig.Log.Where(e => e.Type == KbmEvent.Rel), e => Assert.True(e.Code == code && e.Value > 0));
        rig.Front = false;
        int checks = rig.Checks; await Until(() => rig.Checks >= checks + 2); // the event in flight has gone out
        int sent = rig.Log.Count; checks = rig.Checks; await Until(() => rig.Checks >= checks + 5);
        Assert.Equal(sent, rig.Log.Count);
    }

    [Fact]
    public async Task LosingFocus_LetsGo_AndOnlyNewPressesCountAfterwards()
    {
        await using var rig = new Rig(); await rig.ReadyAsync();
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 1);
        rig.Front = false; await Until(() => rig.Count(Space, 0) == 1); // with no new report from the pad
        int sent = rig.Log.Count, checks = rig.Checks;
        rig.Press(South, East); await Until(() => rig.Checks > checks);
        Assert.Equal(sent, rig.Log.Count);

        rig.Front = true;
        rig.Press(South, East, L1); await Until(() => rig.Log.Count > sent);
        Assert.Equal([new(KbmEvent.Key, Q, 1)], rig.Log.Skip(sent)); // South and East were already down
        rig.Press(); await Until(() => rig.Count(Q, 0) == rig.Count(Q, 1));
        Assert.Equal((1, 0), (rig.Count(Space, 0), rig.Count(E, 0)));
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 2);
    }

    [Fact]
    public async Task ButtonHeldBeforeStarting_IsNotAPress()
    {
        await using var rig = new Rig("xbox", pose: new(Buttons: South));
        await rig.ReadyAsync();
        Assert.Equal(0, rig.Count(Space, 1));
    }

    [Fact]
    public async Task Unplugging_LetsGo_AndPluggingBackWorks()
    {
        await using var rig = new Rig(); await rig.ReadyAsync();
        rig.Press(South, East); await Until(() => rig.Count(Space, 1) == 1 && rig.Count(E, 1) == 1);
        rig.Sim.Connected = false; await Until(() => rig.Count(Space, 0) == 1 && rig.Count(E, 0) == 1);
        rig.Press(); rig.Sim.Connected = true; await rig.ReadyAsync();
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 2);
        Assert.Equal((1, 1), (rig.Count(Space, 0), rig.Count(E, 0)));
    }

    [Fact]
    public async Task Dispose_LetsGoOnce_AndCanRepeat()
    {
        var rig = new Rig(right: "mouse:5"); await rig.ReadyAsync();
        rig.Press(South, East); await Until(() => rig.Count(Space, 1) == 1 && rig.Count(E, 1) == 1);
        var time = Stopwatch.StartNew();
        await Task.WhenAll(rig.Kbm.DisposeAsync().AsTask(), rig.Kbm.DisposeAsync().AsTask());
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(4));
        Assert.Equal((1, 1), (rig.Count(Space, 0), rig.Count(E, 0)));
        await rig.DisposeAsync();
        Assert.Equal((1, 1, 0), (rig.Count(Space, 0), rig.Count(E, 0), rig.Sim.Open));
    }

    [Fact]
    public async Task RefusedRelease_IsTriedAgain()
    {
        await using var rig = new Rig(); await rig.ReadyAsync();
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 1);
        rig.Refuse = true; rig.Front = false; // as when the lock screen takes over
        int checks = rig.Checks; await Until(() => rig.Checks >= checks + 2);
        Assert.Equal(0, rig.Count(Space, 0));
        rig.Refuse = false; await Until(() => rig.Count(Space, 0) == 1);
    }

    [Fact]
    public async Task AnError_LetsGoOfEverything()
    {
        await using var rig = new Rig(); await rig.ReadyAsync();
        rig.Press(South); await Until(() => rig.Count(Space, 1) == 1);
        rig.Fail = true; rig.Press(South, East); // the press of East throws
        await Until(() => rig.Count(Space, 0) == 1);
        await rig.DisposeAsync();
        Assert.Equal(1, rig.Count(Space, 0));
    }

    [Fact]
    public async Task GameInFront_ComparesTheFolderOfTheWindowInFront() // only asks which window is in front
    {
        static LibGame Game(string dir) => new("Manual", "x", "x", dir);
        Assert.False(WindowsKeyboardMouse.GameInFront(Game(Path.Combine(Path.GetTempPath(), "ilmenyx-no-such-game")), null));
        Assert.False(WindowsKeyboardMouse.GameInFront(Game(""), null));
        await Until(() => WindowsKeyboardMouse.ForegroundPath() is not { } p || WindowsKeyboardMouse.GameInFront(Game(Path.GetDirectoryName(p)!), null)); // none on Linux or a locked session; the user may switch windows meanwhile
    }
}
