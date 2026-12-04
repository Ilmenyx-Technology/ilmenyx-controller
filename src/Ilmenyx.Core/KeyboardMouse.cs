// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;

namespace Ilmenyx.Core;

/// <summary>Key and mouse-button names the profile stores, with their evdev codes (linux/input-event-codes.h).</summary>
public static class KbmKeys
{
    public const string MouseLeft = "MouseLeft", MouseRight = "MouseRight", MouseMiddle = "MouseMiddle";

    private static readonly Dictionary<string, ushort> Table = Build();
    public static IReadOnlyCollection<ushort> AllCodes => Table.Values.Distinct().ToList();
    public static IReadOnlyCollection<string> Names => Table.Keys;

    private static Dictionary<string, ushort> Build()
    {
        var t = new Dictionary<string, ushort>();
        const string rows = "QWERTYUIOP" + "ASDFGHJKL" + "ZXCVBNM"; ushort[] starts = [16, 30, 44];
        int[] len = [10, 9, 7]; int r = 0, i = 0;
        foreach (char c in rows) { t[c.ToString()] = (ushort)(starts[r] + i); if (++i == len[r]) { r++; i = 0; } }
        for (int d = 1; d <= 9; d++) t[d.ToString(CultureInfo.InvariantCulture)] = (ushort)(1 + d);
        t["0"] = 11;
        for (int f = 1; f <= 10; f++) t["F" + f.ToString(CultureInfo.InvariantCulture)] = (ushort)(58 + f);
        t["F11"] = 87; t["F12"] = 88;
        foreach (var (n, c) in new (string, ushort)[] { ("Esc", 1), ("Backspace", 14), ("Tab", 15), ("Enter", 28), ("Ctrl", 29), ("Shift", 42), ("Alt", 56), ("Space", 57),
            ("Home", 102), ("Up", 103), ("PageUp", 104), ("Left", 105), ("Right", 106), ("End", 107), ("Down", 108), ("PageDown", 109), ("Insert", 110), ("Delete", 111),
            (MouseLeft, 0x110), (MouseRight, 0x111), (MouseMiddle, 0x112) }) t[n] = c;
        return t;
    }

    public static bool IsKey(string? name) => name is not null && Table.ContainsKey(name);
    public static ushort Code(string name) => Table[name];
    public static bool IsMouseButton(string name) => name is MouseLeft or MouseRight or MouseMiddle;
    /// <summary>Text of a key chip: the name, with mouse buttons spelled out.</summary>
    public static string Label(string name) => name switch { MouseLeft => L.T("Mouse esquerdo"), MouseRight => L.T("Mouse direito"), MouseMiddle => L.T("Mouse do meio"), "Ctrl" => "Ctrl", _ => name };
}

public enum StickMode { None, Wasd, Arrows, Keys, Mouse, Wheel }

/// <summary>What one stick (or the D-pad) does. <see cref="Keys"/> = up, left, down, right (only for <see cref="StickMode.Keys"/>).</summary>
public sealed record StickBinding(StickMode Mode, IReadOnlyList<string> Keys, int Sensitivity = 5, bool InvertY = false)
{
    public static StickBinding Off { get; } = new(StickMode.None, []);
    public const int MinSensitivity = 1, MaxSensitivity = 10;
    public static readonly IReadOnlyList<string> DefaultKeys = ["W", "A", "S", "D"];

    /// <summary>"wasd", "arrows", "keys:W,A,S,D" (up,left,down,right), "mouse:5" or "mouse:5:inv", "wheel"; null or anything invalid is <see cref="Off"/>.</summary>
    public static StickBinding Parse(string? s)
    {
        if (string.IsNullOrEmpty(s)) return Off;
        var p = s.Split(':');
        switch (p[0])
        {
            case "wasd": return new(StickMode.Wasd, []);
            case "arrows": return new(StickMode.Arrows, []);
            case "wheel": return new(StickMode.Wheel, []);
            case "keys" when p.Length == 2 && p[1].Split(',') is { Length: 4 } k && k.All(KbmKeys.IsKey): return new(StickMode.Keys, k);
            case "mouse" when p.Length is 2 or 3:
                if (!int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return Off;
                return new(StickMode.Mouse, [], Math.Clamp(n, MinSensitivity, MaxSensitivity), p.Length == 3 && p[2] == "inv");
        }
        return Off;
    }

    public string Serialize() => Mode switch
    {
        StickMode.Wasd => "wasd", StickMode.Arrows => "arrows", StickMode.Wheel => "wheel",
        StickMode.Keys => "keys:" + string.Join(',', Keys),
        StickMode.Mouse => string.Create(CultureInfo.InvariantCulture, $"mouse:{Math.Clamp(Sensitivity, MinSensitivity, MaxSensitivity)}") + (InvertY ? ":inv" : ""),
        _ => "",
    };

    /// <summary>The four direction keys (up, left, down, right) for the key modes; empty for the others.</summary>
    public IReadOnlyList<string> DirectionKeys => Mode switch
    {
        StickMode.Wasd => DefaultKeys, StickMode.Arrows => ["Up", "Left", "Down", "Right"], StickMode.Keys => Keys, _ => [],
    };
}

/// <summary>"Controller as keyboard and mouse" of a game: the parsed form of <c>GameProfile.KeyboardMouseMap</c> (pad input name → text). Method: docs/controles.md.</summary>
public sealed record KeyboardMouseConfig(StickBinding Left, StickBinding Right, StickBinding DPad, IReadOnlyDictionary<string, string> Buttons)
{
    public const string LeftStickKey = "LeftStick", RightStickKey = "RightStick", DPadKey = "DPad";
    /// <summary>The buttons the editor offers, in order (the triggers are digital here).</summary>
    public static readonly IReadOnlyList<string> MappableButtons =
    [
        GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.L2, GamepadButtons.R2,
        GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.Guide, GamepadButtons.L3, GamepadButtons.R3,
    ];

    public static KeyboardMouseConfig Blank { get; } = new(StickBinding.Off, StickBinding.Off, StickBinding.Off, new Dictionary<string, string>());

    public static KeyboardMouseConfig Parse(IReadOnlyDictionary<string, string>? map)
    {
        if (map is null) return Blank;
        var b = new Dictionary<string, string>();
        foreach (var n in MappableButtons) if (map.TryGetValue(n, out var k) && KbmKeys.IsKey(k)) b[n] = k;
        return new(StickBinding.Parse(map.GetValueOrDefault(LeftStickKey)), StickBinding.Parse(map.GetValueOrDefault(RightStickKey)), StickBinding.Parse(map.GetValueOrDefault(DPadKey)), b);
    }

    /// <summary>The profile map; inputs with nothing are left out, so a blank config is an empty dictionary.</summary>
    public Dictionary<string, string> ToMap()
    {
        var m = new Dictionary<string, string>(Buttons);
        foreach (var (k, s) in new[] { (LeftStickKey, Left), (RightStickKey, Right), (DPadKey, DPad) }) if (s.Mode != StickMode.None) m[k] = s.Serialize();
        return m;
    }

    public bool UsesMouseOrWheel => new[] { Left, Right, DPad }.Any(s => s.Mode is StickMode.Mouse or StickMode.Wheel);

    public const string FirstPerson = "fps", Platform = "platform", Strategy = "strategy", BlankPreset = "blank";
    public static readonly IReadOnlyList<(string Id, string Label)> Presets =
        [(FirstPerson, "Tiro em 1ª pessoa"), (Platform, "Plataforma"), (Strategy, "Estratégia"), (BlankPreset, "Em branco")];

    public static KeyboardMouseConfig Preset(string id)
    {
        static Dictionary<string, string> B(params (string, string)[] p) => p.ToDictionary(x => x.Item1, x => x.Item2);
        var S = GamepadButtons.South; var E = GamepadButtons.East; var W = GamepadButtons.West; var N = GamepadButtons.North;
        return id switch
        {
            FirstPerson => new(StickBinding.Parse("wasd"), StickBinding.Parse("mouse:5"), StickBinding.Off,
                B((S, "Space"), (E, "Ctrl"), (W, "R"), (N, "E"), (GamepadButtons.L1, "G"), (GamepadButtons.R1, "Q"), (GamepadButtons.L2, KbmKeys.MouseRight), (GamepadButtons.R2, KbmKeys.MouseLeft),
                  (GamepadButtons.Select, "Tab"), (GamepadButtons.Start, "Esc"), (GamepadButtons.L3, "Shift"), (GamepadButtons.R3, "V"))),
            Platform => new(StickBinding.Parse("arrows"), StickBinding.Off, StickBinding.Parse("arrows"),
                B((S, "Space"), (E, "Shift"), (W, "Z"), (N, "X"), (GamepadButtons.L1, "Q"), (GamepadButtons.R1, "E"), (GamepadButtons.Select, "Tab"), (GamepadButtons.Start, "Esc"))),
            Strategy => new(StickBinding.Parse("mouse:6"), StickBinding.Parse("wheel"), StickBinding.Parse("arrows"),
                B((S, KbmKeys.MouseLeft), (E, KbmKeys.MouseRight), (W, KbmKeys.MouseMiddle), (N, "Space"), (GamepadButtons.L1, "Ctrl"), (GamepadButtons.R1, "Shift"),
                  (GamepadButtons.Select, "Tab"), (GamepadButtons.Start, "Esc"))),
            _ => Blank,
        };
    }
}

/// <summary>One output event of the translator: <see cref="Key"/> (value 1/0 for a key or mouse button) or <see cref="Rel"/> (a step).</summary>
public readonly record struct KbmEvent(ushort Type, ushort Code, int Value)
{
    public const ushort Key = 1, Rel = 2, RelX = 0, RelY = 1, RelWheel = 8;
}

/// <summary>
/// Pad state to keyboard/mouse events. Keys: each axis presses past <see cref="Press"/> and lets go under <see cref="Release"/> (so a diagonal
/// presses two keys); buttons and triggers likewise. Mouse: radial dead zone, velocity = max speed(sensitivity) × deflection², with the fraction
/// carried between ticks. Wheel: steps per second by deflection. Call <see cref="Tick"/> every few milliseconds while a mouse or wheel is mapped.
/// </summary>
public sealed class KeyboardMouseTranslator(KeyboardMouseConfig cfg)
{
    public const double Press = 0.5, Release = 0.35, MouseDeadzone = 0.15, WheelStepsPerSecond = 12, MaxDt = 0.05;
    private readonly Dictionary<string, bool> latched = [];
    private readonly HashSet<ushort> down = [];
    private double accX, accY, accW;

    /// <summary>Mouse pixels per second at full deflection.</summary>
    public static double MaxSpeed(int sensitivity) => 250 + 150 * (Math.Clamp(sensitivity, StickBinding.MinSensitivity, StickBinding.MaxSensitivity) - 1);

    /// <summary>Pixels per second for a deflection 0..1 (inside the dead zone it is 0; rises monotonically to <see cref="MaxSpeed"/>).</summary>
    public static double Speed(double deflection, int sensitivity)
    {
        double m = Math.Clamp((deflection - MouseDeadzone) / (1 - MouseDeadzone), 0, 1);
        return MaxSpeed(sensitivity) * m * m;
    }

    private bool Hyst(string id, double v) => latched[id] = latched.GetValueOrDefault(id) ? v > Release : v > Press;

    public IReadOnlyList<KbmEvent> Tick(GamepadState s, double dtSeconds)
    {
        double dt = Math.Clamp(dtSeconds, 0, MaxDt);
        var want = new HashSet<ushort>();
        var sources = new (string Id, StickBinding B, double X, double Y)[]
        {
            ("L", cfg.Left, s.LeftX ?? 0, s.LeftY ?? 0), ("R", cfg.Right, s.RightX ?? 0, s.RightY ?? 0), ("D", cfg.DPad, DPadAxis(s, true), DPadAxis(s, false)),
        };
        double vx = 0, vy = 0, wheel = 0;
        foreach (var (id, b, x, y) in sources)
        {
            switch (b.Mode)
            {
                case StickMode.Wasd or StickMode.Arrows or StickMode.Keys:
                    var k = b.DirectionKeys; // up, left, down, right
                    if (Hyst(id + "u", -y)) want.Add(KbmKeys.Code(k[0]));
                    if (Hyst(id + "l", -x)) want.Add(KbmKeys.Code(k[1]));
                    if (Hyst(id + "d", y)) want.Add(KbmKeys.Code(k[2]));
                    if (Hyst(id + "r", x)) want.Add(KbmKeys.Code(k[3]));
                    break;
                case StickMode.Mouse:
                    double r = Math.Sqrt(x * x + y * y);
                    if (r > 0) { double sp = Speed(r, b.Sensitivity); vx += x / r * sp; vy += (b.InvertY ? -y : y) / r * sp; }
                    break;
                case StickMode.Wheel:
                    wheel += -GamepadMath.ApplyDeadzone(x, y, MouseDeadzone).Y * WheelStepsPerSecond;
                    break;
            }
        }
        foreach (var (name, key) in cfg.Buttons)
        {
            bool on = name is GamepadButtons.L2 or GamepadButtons.R2 ? Hyst("B" + name, GamepadView.Trigger(s, name == GamepadButtons.L2)) : s.Buttons.Contains(name);
            if (on) want.Add(KbmKeys.Code(key));
        }
        var o = new List<KbmEvent>();
        foreach (var c in down.Where(c => !want.Contains(c)).OrderBy(c => c).ToList()) { down.Remove(c); o.Add(new(KbmEvent.Key, c, 0)); }
        foreach (var c in want.Where(c => !down.Contains(c)).OrderBy(c => c).ToList()) { down.Add(c); o.Add(new(KbmEvent.Key, c, 1)); }
        accX += vx * dt; accY += vy * dt; accW += wheel * dt;
        Emit(o, KbmEvent.RelX, ref accX); Emit(o, KbmEvent.RelY, ref accY); Emit(o, KbmEvent.RelWheel, ref accW);
        return o;
    }

    private static void Emit(List<KbmEvent> o, ushort code, ref double acc)
    {
        int n = (int)acc; // toward zero: the remainder keeps its sign and carries on
        if (n != 0) { o.Add(new(KbmEvent.Rel, code, n)); acc -= n; }
    }

    private static double DPadAxis(GamepadState s, bool horizontal)
    {
        var b = s.Buttons;
        int fromButtons = horizontal ? (b.Contains(GamepadButtons.DPadRight) ? 1 : 0) - (b.Contains(GamepadButtons.DPadLeft) ? 1 : 0)
                                     : (b.Contains(GamepadButtons.DPadDown) ? 1 : 0) - (b.Contains(GamepadButtons.DPadUp) ? 1 : 0);
        return fromButtons != 0 ? fromButtons : (horizontal ? s.DPadX : s.DPadY) ?? 0;
    }
}
