// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Statistics of the report rate over the sliding window (Hz are from the median interval and the 5th/95th percentile intervals; jitter is the interval standard deviation).</summary>
public sealed record RateStats(double MedianHz, double MinHz, double MaxHz, double JitterMs, int Samples);

/// <summary>
/// Report rate of a pad from the SYN_REPORT timestamps (microseconds, the kernel's own clock; only differences matter). Keeps the last
/// <c>window</c> intervals; gaps over <see cref="MaxGapUs"/> (an idle pad that reports only on change) are not counted. Thread safe.
/// </summary>
public sealed class ReportRateMeter(int window = 256)
{
    public const long MaxGapUs = 250_000; public const int MinSamples = 16;
    private readonly Queue<long> _d = new(); private readonly object _lock = new(); private long _last;

    public void Add(long timeUs)
    {
        if (timeUs <= 0) return;
        lock (_lock)
        {
            long dt = timeUs - _last;
            if (_last > 0 && dt > 0 && dt <= MaxGapUs) { if (_d.Count == window) _d.Dequeue(); _d.Enqueue(dt); }
            _last = timeUs;
        }
    }

    public void Reset() { lock (_lock) { _d.Clear(); _last = 0; } }

    public RateStats? Stats()
    {
        long[] v; lock (_lock) v = [.. _d];
        if (v.Length < MinSamples) return null;
        Array.Sort(v);
        double Pct(double p) => v[Math.Clamp((int)Math.Round(p * (v.Length - 1)), 0, v.Length - 1)];
        double med = Pct(0.5), mean = v.Average(), sd = Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Length);
        return new(1e6 / med, 1e6 / Pct(0.95), 1e6 / Math.Max(1, Pct(0.05)), sd / 1000, v.Length);
    }

    public static string Text(RateStats? s, GamepadBus bus)
    {
        string via = bus == GamepadBus.Usb ? "USB" : bus == GamepadBus.Bluetooth ? "Bluetooth" : L.T("outra conexão");
        if (s is null) return L.T($"Taxa de leitura: mova um analógico para medir ({via})");
        return L.T($"Taxa de leitura: ~{Math.Round(s.MedianHz):0} Hz ({Math.Round(s.MinHz):0}–{Math.Round(s.MaxHz):0} Hz, oscilação {s.JitterMs:0.0} ms) · {via}");
    }
}

/// <summary>One reading of the motion sensors: accelerometer (any consistent unit, only the direction is used) and gyroscope in degrees per second.</summary>
public readonly record struct MotionSample(long TimeUs, double Ax, double Ay, double Az, double Gx, double Gy, double Gz);

/// <summary>
/// Tilt from a complementary filter of accelerometer and gyroscope. Axes follow the kernel's pad motion devices (hid-playstation: X right, Y up, Z toward the player),
/// right-handed: pitch is the rotation about X (forward/back), roll about Z (sides), yaw about Y. The accelerometer angle corrects the integrated gyro
/// (weight 1-alpha per update) so the drift does not build up; yaw has no reference and is shown as a rate. <see cref="Zero"/> makes the current pose the origin.
/// </summary>
public sealed class MotionFilter(double alpha = 0.98)
{
    private long _t; private bool _init; private double _pitch, _roll, _p0, _r0;
    public double PitchDeg => Wrap(_pitch - _p0);
    public double RollDeg => Wrap(_roll - _r0);
    /// <summary>Last gyro rates (deg/s): pitch (X), roll (Z), yaw (Y).</summary>
    public double PitchRate { get; private set; }
    public double RollRate { get; private set; }
    public double YawRate { get; private set; }
    /// <summary>Everything is exactly zero: a working sensor always feels gravity, so this pad has none (copies of the DualShock 4) or it is broken.</summary>
    public bool Silent { get; private set; }
    public double TotalRate => Math.Sqrt(PitchRate * PitchRate + RollRate * RollRate + YawRate * YawRate);

    private static double Wrap(double d) => d > 180 ? d - 360 : d < -180 ? d + 360 : d;
    private static double Deg(double r) => r * 180 / Math.PI;

    public void Zero() { _p0 = _pitch; _r0 = _roll; }

    public void Feed(MotionSample s)
    {
        PitchRate = s.Gx; RollRate = s.Gz; YawRate = s.Gy;
        Silent = s is { Ax: 0, Ay: 0, Az: 0, Gx: 0, Gy: 0, Gz: 0 };
        double norm = Math.Sqrt(s.Ax * s.Ax + s.Ay * s.Ay + s.Az * s.Az);
        bool haveAccel = norm > 1e-9;
        double ap = haveAccel ? Deg(Math.Atan2(-s.Az, s.Ay)) : _pitch, ar = haveAccel ? Deg(Math.Atan2(s.Ax, s.Ay)) : _roll;
        if (!_init) { if (!haveAccel) return; _pitch = ap; _roll = ar; _t = s.TimeUs; _init = true; return; }
        double dt = Math.Clamp((s.TimeUs - _t) / 1e6, 0, 0.1); _t = s.TimeUs;
        // The accelerometer angle is taken on the shortest way around, so crossing +-180 does not make the filter spin.
        _pitch = Blend(_pitch + s.Gx * dt, ap); _roll = Blend(_roll + s.Gz * dt, ar);
    }

    private double Blend(double gyroAngle, double accelAngle)
    {
        double diff = Wrap(accelAngle - gyroAngle);
        return Wrap(gyroAngle + (1 - alpha) * diff);
    }
}

/// <summary>Touch points on the pad's touchpad: each finger as 0..1 (left to right, top to bottom), and whether the pad is clicked.</summary>
public sealed record TouchpadState(IReadOnlyList<(double X, double Y)> Touches, bool Click)
{
    public static TouchpadState Empty { get; } = new([], false);
}

/// <summary>Low-battery alerts: 15% and 5%, each once per discharge. Re-armed while charging or when the level rises 5 points above the threshold.</summary>
public sealed class BatteryAlertTracker
{
    public static readonly int[] Thresholds = [15, 5];
    private readonly Dictionary<string, HashSet<int>> _fired = [];

    /// <summary>The threshold (15 or 5) that was just crossed for this pad, or null. A pad that appears already under both thresholds fires only the lower one.</summary>
    public int? Feed(string id, int? percent, string? status)
    {
        if (!_fired.TryGetValue(id, out var fired)) _fired[id] = fired = [];
        if (percent is not { } p) return null;
        if (status is "Charging" or "Full") { fired.Clear(); return null; }
        foreach (int t in Thresholds) if (p > t + 5) fired.Remove(t);
        foreach (int t in Thresholds.OrderBy(t => t)) // lowest first
        {
            if (p > t || fired.Contains(t)) continue;
            foreach (int u in Thresholds) if (u >= t) fired.Add(u);
            return t;
        }
        return null;
    }

    public void Forget(string id) => _fired.Remove(id);
}

public enum HotkeyMode { Off, GuideStart, HoldGuide }

public static class HotkeyModes
{
    public static string Id(HotkeyMode m) => m switch { HotkeyMode.GuideStart => "guide-start", HotkeyMode.HoldGuide => "hold-guide", _ => "off" };
    public static HotkeyMode Parse(string? s) => s switch { "guide-start" => HotkeyMode.GuideStart, "hold-guide" => HotkeyMode.HoldGuide, _ => HotkeyMode.Off };
    /// <summary>The saved choice; who never chose gets Guide + Start on Windows, where it opens the panel over the game, and nothing on Linux.</summary>
    public static HotkeyMode Saved(string? s, bool windows) => s is null && windows ? HotkeyMode.GuideStart : Parse(s);
}

/// <summary>
/// Detects the hotkey from the pressed buttons of one pad. "Guide + Start": Guide first, then Start, with both down. "Hold Guide": Guide alone down for
/// <see cref="HoldMs"/>. Each one fires once and only again after Guide is released; releasing early cancels. Call <see cref="Tick"/> on a timer too (a pad reports only on change).
/// </summary>
public sealed class HotkeyDetector(HotkeyMode mode, long holdMs = 3000)
{
    public long HoldMs => holdMs;
    private IReadOnlySet<string> _last = new HashSet<string>();
    private long _guideAt = -1, _startAt = -1; private bool _fired;

    public bool Tick(long nowMs) => Feed(_last, nowMs);

    public bool Feed(IReadOnlySet<string> buttons, long nowMs)
    {
        _last = buttons;
        bool guide = buttons.Contains(GamepadButtons.Guide), start = buttons.Contains(GamepadButtons.Start);
        if (!guide) { _guideAt = -1; _fired = false; } else if (_guideAt < 0) _guideAt = nowMs;
        if (!start) _startAt = -1; else if (_startAt < 0) _startAt = nowMs;
        if (mode == HotkeyMode.Off || _fired || !guide) return false;
        bool hit = mode == HotkeyMode.GuideStart ? start && _guideAt <= _startAt
                                                 : !start && nowMs - _guideAt >= holdMs;
        if (hit) _fired = true;
        return hit;
    }
}
