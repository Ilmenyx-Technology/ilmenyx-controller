// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>View logic of the Controles page, kept free of UI types so it can be unit tested.</summary>
public static class GamepadView
{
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
