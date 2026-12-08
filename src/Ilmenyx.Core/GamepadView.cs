// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Which drawing the Controles page uses: a model-specific silhouette, or the generic vector pad.</summary>
public enum ArtModel { Generic, Xbox360, XboxSeries, DualShock4, DualSense, ProController, ProController2 }

/// <summary>View logic of the Controles page, kept free of UI types so it can be unit tested.</summary>
public static class GamepadView
{
    /// <summary>Microsoft (045e) Xbox One, Elite and Series pads, from the kernel's xpad/hid tables: 02d1, 02dd, 02e0, 02e3, 02ea, 02fd, 0b00, 0b05, 0b12, 0b13, 0b20, 0b21, 0b22. The Adaptive Controller (0b0a) has another shape and is left out.</summary>
    private static readonly HashSet<int> XboxSeriesPids = [0x02d1, 0x02dd, 0x02e0, 0x02e3, 0x02ea, 0x02fd, 0x0b00, 0x0b05, 0x0b12, 0x0b13, 0x0b20, 0x0b21, 0x0b22];

    /// <summary>Xbox family: the Xbox One/Series silhouette for the pids above, otherwise the Xbox 360 one; PlayStation: DualSense (054c:0ce6, 0df2) or the DualShock 4 one (also the default for other PlayStation pads); Nintendo Pro Controller (057e:2009) the Pro silhouette, and the Switch 2 Pro Controller (057e:2069) the same with the GL/GR paddles; other Nintendo/generic pads: the generic drawing.</summary>
    public static ArtModel ArtFor(GamepadInfo g) => g.Family switch
    {
        GamepadFamily.Xbox when g.Vid == 0x045e && XboxSeriesPids.Contains(g.Pid) => ArtModel.XboxSeries,
        GamepadFamily.Xbox => ArtModel.Xbox360,
        GamepadFamily.PlayStation => g.Vid == 0x054c && g.Pid is 0x0ce6 or 0x0df2 ? ArtModel.DualSense : ArtModel.DualShock4,
        GamepadFamily.Nintendo when g.Vid == 0x057e && g.Pid == 0x2009 => ArtModel.ProController,
        GamepadFamily.Nintendo when g.Vid == 0x057e && g.Pid == 0x2069 => ArtModel.ProController2,
        _ => ArtModel.Generic,
    };

    /// <summary>Parts every drawing must expose so that nothing pressed stays dark (stick caps are "LeftStick"/"RightStick").</summary>
    public static readonly IReadOnlyList<string> RequiredParts =
    [
        GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North, GamepadButtons.L1, GamepadButtons.R1, GamepadButtons.L2, GamepadButtons.R2,
        GamepadButtons.Select, GamepadButtons.Start, GamepadButtons.Guide, GamepadButtons.L3, GamepadButtons.R3,
        GamepadButtons.DPadUp, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight, "LeftStick", "RightStick",
    ];

    public const double StickMoved = 0.1, TriggerPressed = 0.05;

    /// <summary>Trigger 0..1: the analog value, or 0/1 from the L2/R2 button when the pad has no analog trigger.</summary>
    public static double Trigger(GamepadState s, bool left) => (left ? s.LeftTrigger : s.RightTrigger) ?? (s.Buttons.Contains(left ? GamepadButtons.L2 : GamepadButtons.R2) ? 1 : 0);

    /// <summary>Names of the parts to light: pressed buttons, triggers past a small threshold, and sticks off center ("LeftStick", "RightStick").</summary>
    public static IReadOnlySet<string> Lit(GamepadState s)
    {
        var set = new HashSet<string>(s.Buttons);
        if (Trigger(s, true) > TriggerPressed) set.Add(GamepadButtons.L2); else set.Remove(GamepadButtons.L2);
        if (Trigger(s, false) > TriggerPressed) set.Add(GamepadButtons.R2); else set.Remove(GamepadButtons.R2);
        if (Math.Sqrt(Math.Pow(s.LeftX ?? 0, 2) + Math.Pow(s.LeftY ?? 0, 2)) > StickMoved) set.Add("LeftStick");
        if (Math.Sqrt(Math.Pow(s.RightX ?? 0, 2) + Math.Pow(s.RightY ?? 0, 2)) > StickMoved) set.Add("RightStick");
        return set;
    }

    /// <summary>Face-button label by family and position (South/East/West/North). PlayStation is drawn as shapes by the UI, not text.</summary>
    public static string FaceLabel(GamepadFamily family, string button) => (family, button) switch
    {
        (GamepadFamily.Nintendo, GamepadButtons.South) => "B", (GamepadFamily.Nintendo, GamepadButtons.East) => "A",
        (GamepadFamily.Nintendo, GamepadButtons.West) => "Y", (GamepadFamily.Nintendo, GamepadButtons.North) => "X",
        (_, GamepadButtons.South) => "A", (_, GamepadButtons.East) => "B", (_, GamepadButtons.West) => "X", (_, GamepadButtons.North) => "Y",
        _ => "",
    };

    public static string DriftText(DriftVerdict v) => v switch
    {
        DriftVerdict.Drift => L.T("Deriva: o analógico não volta ao centro"),
        DriftVerdict.Possible => L.T("Possível deriva: o analógico está fora do centro"),
        _ => L.T("Sem deriva"),
    };
}

/// <summary>Fixed-size trail of the last stick samples (oldest dropped).</summary>
public sealed class TrailBuffer(int capacity = 200)
{
    private readonly Queue<(double X, double Y)> _q = new();
    public int Count => _q.Count;
    public void Add(double x, double y) { if (_q.Count == capacity) _q.Dequeue(); _q.Enqueue((x, y)); }
    public IReadOnlyList<(double X, double Y)> Snapshot() => [.. _q];
    public void Clear() => _q.Clear();
}
