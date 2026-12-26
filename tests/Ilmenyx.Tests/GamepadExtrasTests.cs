// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;
using Xunit;

namespace Ilmenyx.Tests;

public sealed class GamepadExtrasTests
{
    private static HashSet<string> B(params string[] b) => [.. b];

    // ---- report rate ----
    [Fact]
    public void RateIsTheMedianOfTheIntervals()
    {
        var m = new ReportRateMeter(); Assert.Null(m.Stats());
        for (int i = 0; i < 100; i++) m.Add(1_000_000 + i * 4000L); // 250 Hz
        var s = m.Stats()!;
        Assert.Equal(250, s.MedianHz, 1); Assert.Equal(250, s.MinHz, 1); Assert.Equal(250, s.MaxHz, 1); Assert.Equal(0, s.JitterMs, 3);
    }

    [Fact]
    public void RateIgnoresIdleGapsAndShowsJitter()
    {
        var m = new ReportRateMeter(); long t = 5_000_000;
        for (int i = 0; i < 60; i++) { t += i % 2 == 0 ? 7000 : 9000; m.Add(t); }
        t += 2_000_000; m.Add(t); // idle gap: not an interval
        var s = m.Stats()!;
        Assert.Equal(59, s.Samples); Assert.InRange(s.MedianHz, 108, 144); Assert.True(s.JitterMs > 0.5); Assert.True(s.MinHz < s.MaxHz);
        Assert.Null(new ReportRateMeter().Stats());
    }

    [Fact]
    public void RateWindowSlides()
    {
        var m = new ReportRateMeter(32); long t = 1_000_000;
        for (int i = 0; i < 40; i++) { t += 10_000; m.Add(t); } // 100 Hz
        for (int i = 0; i < 40; i++) { t += 1_000; m.Add(t); } // then 1000 Hz
        Assert.Equal(1000, m.Stats()!.MedianHz, 0); Assert.Equal(32, m.Stats()!.Samples);
    }

    [Fact]
    public void AccumulatorCarriesTheReportTimestamp()
    {
        var acc = new GamepadAccumulator(new Dictionary<int, AbsRange>());
        acc.Apply(new InputEvent(0, 0, 0, 12_345_678));
        Assert.Equal(12_345_678, acc.Snapshot().TimeUs);
        var raw = new byte[InputEvent.Size]; System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(raw, 3); System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(8), 250);
        Assert.Equal(3_000_250, InputEvent.Decode(raw).TimeUs);
    }

    // ---- touchpad ----
    [Fact]
    public void TouchpadTracksTwoFingersAndClick()
    {
        var a = new TouchpadAccumulator(0, 1920, 0, 940);
        a.Apply(new(3, 0x2f, 0)); a.Apply(new(3, 0x39, 5)); a.Apply(new(3, 0x35, 960)); a.Apply(new(3, 0x36, 470));
        a.Apply(new(3, 0x2f, 1)); a.Apply(new(3, 0x39, 6)); a.Apply(new(3, 0x35, 1920)); a.Apply(new(3, 0x36, 0));
        a.Apply(new(3, 0x2f, 2)); a.Apply(new(3, 0x39, 7)); // third finger: ignored
        a.Apply(new(1, 0x110, 1));
        var s = a.Snapshot();
        Assert.Equal(2, s.Touches.Count); Assert.Equal((0.5, 0.5), s.Touches[0]); Assert.Equal((1.0, 0.0), s.Touches[1]); Assert.True(s.Click);
        a.Apply(new(3, 0x2f, 0)); a.Apply(new(3, 0x39, -1)); a.Apply(new(1, 0x110, 0));
        s = a.Snapshot(); Assert.Single(s.Touches); Assert.False(s.Click);
    }

    // ---- motion ----
    [Fact]
    public void MotionAccumulatorScalesByResolution()
    {
        var acc = new MotionAccumulator(new Dictionary<int, double> { [0] = 8192, [3] = 1024 });
        acc.Apply(new(3, 0, 8192, 9)); acc.Apply(new(3, 1, 4096)); acc.Apply(new(3, 3, 2048));
        var s = acc.Snapshot(); Assert.Equal(1, s.Ax); Assert.Equal(4096, s.Ay); Assert.Equal(2, s.Gx); Assert.Equal(9, s.TimeUs);
    }

    private static MotionSample M(long t, double ax, double ay, double az, double gx = 0, double gy = 0, double gz = 0) => new(t, ax, ay, az, gx, gy, gz);

    [Fact]
    public void FilterReadsTiltFromGravity()
    {
        var f = new MotionFilter();
        f.Feed(M(0, 0, 1, 0)); Assert.Equal(0, f.PitchDeg, 3); Assert.Equal(0, f.RollDeg, 3); // flat: gravity on Y
        var none = new MotionFilter(); none.Feed(default); Assert.True(none.Silent); none.Feed(M(0, 0, 1, 0)); Assert.False(none.Silent); // a real copy of the DualShock 4 sends only zeros
        var g = new MotionFilter(); g.Feed(M(0, 0.5, Math.Sqrt(3) / 2, 0)); Assert.Equal(30, g.RollDeg, 2);
        var h = new MotionFilter(); h.Feed(M(0, 0, Math.Sqrt(3) / 2, -0.5)); Assert.Equal(30, h.PitchDeg, 2);
    }

    [Fact]
    public void FilterIntegratesGyroAndTheAccelerometerPullsItBack()
    {
        var f = new MotionFilter(); long t = 0; f.Feed(M(t, 0, 1, 0));
        for (int i = 0; i < 100; i++) { t += 10_000; f.Feed(M(t, 0, 1, 0, gx: 90)); } // 1 s at 90 deg/s with the accel still saying "flat"
        Assert.InRange(f.PitchDeg, 20, 60); // the pull-back limits the growth (about rate x 0.5 s), not 90
        Assert.Equal(90, f.PitchRate); Assert.Equal(90, f.TotalRate);
        for (int i = 0; i < 1000; i++) { t += 10_000; f.Feed(M(t, 0, 1, 0)); }
        Assert.InRange(f.PitchDeg, -0.5, 0.5); // settles back to the accelerometer
    }

    [Fact]
    public void FilterZeroMakesThePoseTheOrigin()
    {
        var f = new MotionFilter(); f.Feed(M(0, 0.5, Math.Sqrt(3) / 2, 0)); Assert.Equal(30, f.RollDeg, 2);
        f.Zero(); Assert.Equal(0, f.RollDeg, 3);
        f.Feed(M(10_000, 0, 1, 0)); Assert.True(f.RollDeg < 0); // flat is now "-30" from the new origin
    }

    [Fact]
    public void FilterSurvivesNoAccelerometerAndBigGaps()
    {
        var f = new MotionFilter(); f.Feed(M(0, 0, 0, 0)); Assert.Equal(0, f.PitchDeg); // no gravity yet: not initialised, no NaN
        f.Feed(M(1, 0, 1, 0)); f.Feed(M(60_000_000, 0, 1, 0, gx: 1000)); // a minute later: dt is clamped
        Assert.False(double.IsNaN(f.PitchDeg)); Assert.InRange(f.PitchDeg, -180, 180);
    }

    // ---- battery alerts ----
    [Fact]
    public void BatteryAlertFiresOncePerThresholdAndRearms()
    {
        var t = new BatteryAlertTracker();
        Assert.Null(t.Feed("a", 40, "Discharging")); Assert.Null(t.Feed("a", 16, "Discharging"));
        Assert.Equal(15, t.Feed("a", 15, "Discharging")); Assert.Null(t.Feed("a", 14, "Discharging")); Assert.Null(t.Feed("a", 10, "Discharging"));
        Assert.Equal(5, t.Feed("a", 5, "Discharging")); Assert.Null(t.Feed("a", 4, "Discharging"));
        Assert.Null(t.Feed("a", 4, "Charging")); // charging re-arms
        Assert.Equal(15, t.Feed("a", 12, "Discharging"));
        Assert.Null(t.Feed("a", 18, "Discharging")); Assert.Null(t.Feed("a", 14, "Discharging")); // 18 is not above 15+5: still disarmed
        Assert.Null(t.Feed("a", 21, "Discharging")); Assert.Equal(15, t.Feed("a", 15, "Discharging")); // 21 re-armed it
    }

    [Fact]
    public void BatteryAlertStartingLowFiresOnlyTheLowerOne()
    {
        var t = new BatteryAlertTracker();
        Assert.Equal(5, t.Feed("a", 3, "Discharging")); Assert.Null(t.Feed("a", 2, "Discharging")); Assert.Null(t.Feed("a", 3, null));
        Assert.Null(t.Feed("a", null, "Discharging")); // unknown level: nothing
        Assert.Equal(15, t.Feed("b", 14, null)); // another pad is independent; no status counts as discharging
        Assert.Null(t.Feed("b", 100, "Full")); Assert.Equal(5, t.Feed("b", 5, "Discharging"));
    }

    // ---- hotkey ----
    [Fact]
    public void GuidePlusStartNeedsTheOrderAndFiresOnce()
    {
        var d = new HotkeyDetector(HotkeyMode.GuideStart);
        Assert.False(d.Feed(B("Start"), 0)); Assert.False(d.Feed(B("Start", "Guide"), 100)); // Start first: no
        Assert.False(d.Feed(B(), 200));
        Assert.False(d.Feed(B("Guide"), 300)); Assert.True(d.Feed(B("Guide", "Start"), 400));
        Assert.False(d.Feed(B("Guide", "Start"), 500)); Assert.False(d.Tick(600)); // once
        Assert.False(d.Feed(B("Start"), 700)); Assert.False(d.Feed(B("Guide", "Start"), 800)); // Guide released in between: Start came first again
        d.Feed(B(), 900); d.Feed(B("Guide"), 1000); Assert.True(d.Feed(B("Guide", "Start"), 1100)); // re-armed after release
    }

    [Fact]
    public void HoldNeedsThreeSecondsAndReleaseCancels()
    {
        var d = new HotkeyDetector(HotkeyMode.HoldGuide);
        Assert.False(d.Feed(B("Guide"), 0)); Assert.False(d.Tick(2900)); Assert.True(d.Tick(3000)); Assert.False(d.Tick(4000)); // once
        d.Feed(B(), 4100); Assert.False(d.Feed(B("Guide"), 5000)); d.Feed(B(), 7000); Assert.False(d.Tick(8500)); // released at 2 s: cancelled
        Assert.False(d.Feed(B("Guide"), 9000)); Assert.False(d.Feed(B("Guide", "Start"), 9500)); Assert.False(d.Tick(12500)); // Start in the mix is not a hold
    }

    [Fact]
    public void HotkeyOffNeverFiresAndModesParse()
    {
        var d = new HotkeyDetector(HotkeyMode.Off); d.Feed(B("Guide"), 0); Assert.False(d.Feed(B("Guide", "Start"), 9000)); Assert.False(d.Tick(20000));
        Assert.Equal(HotkeyMode.GuideStart, HotkeyModes.Parse(HotkeyModes.Id(HotkeyMode.GuideStart))); Assert.Equal(HotkeyMode.HoldGuide, HotkeyModes.Parse("hold-guide"));
        Assert.Equal(HotkeyMode.Off, HotkeyModes.Parse("x")); Assert.Equal(HotkeyMode.Off, HotkeyModes.Parse(null));
        Assert.Equal(3000, new HotkeyDetector(HotkeyMode.HoldGuide).HoldMs);
    }

    [Fact]
    public void ConfirmSoundIsAValidShortWav()
    {
        var w = ConfirmSound.Wav();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(w, 0, 4)); Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(w, 8, 4));
        Assert.Equal(w.Length - 8, BitConverter.ToInt32(w, 4)); Assert.InRange(w.Length, 4000, 10000);
        Assert.Equal(0, BitConverter.ToInt16(w, 44)); // starts with a fade-in, no click
    }
}
