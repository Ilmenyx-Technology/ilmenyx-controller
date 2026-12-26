// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

public enum GamepadFamily { Xbox, PlayStation, Nintendo, Generic }
public enum GamepadBus { Usb, Bluetooth, Other }

/// <summary>Stable id (vid:pid:uniq-or-phys), not the eventN number, which changes between plugs.</summary>
public sealed record GamepadInfo(string Id, string Name, int Vid, int Pid, GamepadBus Bus, GamepadFamily Family, string EventPath)
{
    /// <summary>evdev nodes of the same physical pad: the touchpad (DualShock 4, DualSense) and the motion sensors (also the Pro Controller IMU). Null when it has none.</summary>
    public string? TouchpadPath { get; init; }
    public string? MotionPath { get; init; }
    public static GamepadFamily FamilyFor(int vid) => vid switch { 0x045e => GamepadFamily.Xbox, 0x054c => GamepadFamily.PlayStation, 0x057e => GamepadFamily.Nintendo, _ => GamepadFamily.Generic };
}

public sealed record GamepadBattery(int? Percent, string? Status)
{
    /// <summary>The pad only reports a level (low, medium, full): the percentage stands for it and is shown with "~".</summary>
    public bool Approximate { get; init; }
    public string? PercentText => Percent is { } p ? (Approximate ? "~" : "") + p : null;
}
/// <summary>Multicolor LED color (0..255 each); CanWrite only when the file is writable by the current user.</summary>
public sealed record GamepadLight(int Red, int Green, int Blue, bool CanWrite)
{
    /// <summary>False when the pad cannot say its current color (raw HID on Windows): it can still be set.</summary>
    public bool Known { get; init; } = true;
}

public static class GamepadButtons
{
    public const string South = "South", East = "East", West = "West", North = "North", L1 = "L1", R1 = "R1", L2 = "L2", R2 = "R2",
        L3 = "L3", R3 = "R3", Select = "Select", Start = "Start", Guide = "Guide",
        DPadUp = "DPadUp", DPadDown = "DPadDown", DPadLeft = "DPadLeft", DPadRight = "DPadRight";

    /// <summary>The buttons a per-game remap can move (the ones the virtual Xbox pad has as keys). Triggers and the D-pad are axes there, so they stay as they are.</summary>
    public static readonly IReadOnlyList<string> Remappable = [South, East, West, North, L1, R1, Select, Start, Guide, L3, R3];

    /// <summary>The buttons <paramref name="pressed"/> after the remap: a pressed button gives its target (itself when not remapped); not remappable names pass through.</summary>
    public static IReadOnlySet<string> Remap(IReadOnlySet<string> pressed, IReadOnlyDictionary<string, string>? remap)
    {
        if (remap is not { Count: > 0 }) return pressed;
        var o = new HashSet<string>();
        foreach (var b in pressed) o.Add(remap.TryGetValue(b, out var t) ? t : b);
        return o;
    }
}

/// <summary>Immutable snapshot. Axes are null when the device lacks them. Sticks: -1..1, positive = right/down (evdev convention); triggers 0..1.</summary>
public sealed record GamepadState(double? LeftX, double? LeftY, double? RightX, double? RightY, double? LeftTrigger, double? RightTrigger, int? DPadX, int? DPadY, IReadOnlySet<string> Buttons)
{
    /// <summary>Kernel timestamp (microseconds) of the report this snapshot came from; 0 when unknown. Used for the report rate.</summary>
    public long TimeUs { get; init; }
    public static GamepadState Empty { get; } = new(null, null, null, null, null, null, null, null, new HashSet<string>());
    public bool AnyButton => Buttons.Count > 0;
}

public static class GamepadMath
{
    /// <summary>Maps a raw stick value to -1..1 around the range center; |offset| &lt;= flat gives 0 (flat is the kernel's own dead zone).</summary>
    public static double Normalize(double value, double min, double max, double flat = 0)
    {
        double half = (max - min) / 2;
        if (half <= 0) return 0;
        double d = value - (min + max) / 2, a = Math.Abs(d);
        if (a <= flat || flat >= half) return 0;
        return Math.Clamp(Math.Sign(d) * (a - flat) / (half - flat), -1, 1);
    }

    /// <summary>Trigger raw value to 0..1 over its own range.</summary>
    public static double NormalizeTrigger(double value, double min, double max) => max <= min ? 0 : Math.Clamp((value - min) / (max - min), 0, 1);

    /// <summary>Radial dead zone: inside it gives (0,0); outside, rescales so the output starts at 0 and keeps the direction.</summary>
    public static (double X, double Y) ApplyDeadzone(double x, double y, double deadzone)
    {
        double m = Math.Sqrt(x * x + y * y);
        if (m <= deadzone || m == 0) return (0, 0);
        double scaled = Math.Min(1, (m - deadzone) / (1 - deadzone));
        return (x / m * scaled, y / m * scaled);
    }

    /// <summary>Response curve on the magnitude (0..1) after the dead zone: "suave" = m^2 (finer near the center), "agressiva" = sqrt(m) (fast start), anything else linear.</summary>
    public static double Curve(double m, string? curve) => curve switch { ResponseCurves.Soft => m * m, ResponseCurves.Aggressive => Math.Sqrt(m), _ => m };

    /// <summary>Radial dead zone (rescaled so the full range is kept), then the response curve on the magnitude; the direction never changes.</summary>
    public static (double X, double Y) ApplyResponse(double x, double y, double deadzone, string? curve)
    {
        var (dx, dy) = deadzone > 0 ? ApplyDeadzone(x, y, deadzone) : (x, y);
        double m = Math.Sqrt(dx * dx + dy * dy);
        if (m == 0 || ResponseCurves.Normalize(curve) == ResponseCurves.Linear) return (dx, dy);
        double c = Curve(Math.Min(1, m), curve) / m;
        return (dx * c, dy * c);
    }

    /// <summary>
    /// 0..1: smallest over largest per-angle maximum magnitude, with 32 angle buckets. A bucket never visited counts as 0, so a partial
    /// sweep scores low (it measures the travel actually exercised). Null with fewer than 8 samples.
    /// </summary>
    public static double? Circularity(IReadOnlyList<(double X, double Y)> samples)
    {
        const int Buckets = 32;
        if (samples.Count < 8) return null;
        var max = new double[Buckets];
        foreach (var (x, y) in samples)
        {
            double m = Math.Sqrt(x * x + y * y);
            if (m < 0.2) continue;
            int b = (int)((Math.Atan2(y, x) + Math.PI) / (2 * Math.PI) * Buckets) % Buckets;
            max[b] = Math.Max(max[b], m);
        }
        double hi = max.Max();
        return hi <= 0 ? null : max.Min() / hi;
    }
}

public static class ResponseCurves
{
    public const string Linear = "linear", Soft = "suave", Aggressive = "agressiva";
    public static readonly IReadOnlyList<string> All = [Linear, Soft, Aggressive];
    /// <summary>The known curve id, or linear (null, empty and unknown values).</summary>
    public static string Normalize(string? c) => c is Soft or Aggressive ? c : Linear;
}

public enum DriftVerdict { None, Possible, Drift }

/// <summary>
/// Stick drift: "at rest" = no button pressed. Possible after half of <paramref name="samplesForDrift"/> consecutive samples with magnitude over
/// <paramref name="threshold"/>, Drift after all of them. Any button or a return under the threshold restarts the count.
/// It cannot tell a held stick from drift, so the UI must ask the user to let go.
/// </summary>
public sealed class DriftDetector(double threshold = 0.15, int samplesForDrift = 30)
{
    private int _run; private double _sx, _sy;
    public DriftVerdict Verdict => _run >= samplesForDrift ? DriftVerdict.Drift : _run >= Math.Max(1, samplesForDrift / 2) ? DriftVerdict.Possible : DriftVerdict.None;
    /// <summary>Mean offset over the current run (0,0 when none).</summary>
    public (double X, double Y) Offset => _run == 0 ? (0, 0) : (_sx / _run, _sy / _run);
    public double OffsetMagnitude { get { var (x, y) = Offset; return Math.Sqrt(x * x + y * y); } }

    public DriftVerdict Feed(double x, double y, bool anyButtonPressed)
    {
        if (anyButtonPressed || Math.Sqrt(x * x + y * y) <= threshold) { _run = 0; _sx = _sy = 0; }
        else { _run++; _sx += x; _sy += y; }
        return Verdict;
    }
}
