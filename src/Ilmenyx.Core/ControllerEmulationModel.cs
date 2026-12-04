// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;

namespace Ilmenyx.Core;

/// <summary>What the virtual pad announces itself as (the real xpad names and USB ids).</summary>
public sealed record EmulationIdentity(string Id, string Label, string Name, int Vid, int Pid);

/// <summary>The corrections a game's profile asks of the pad: dead zone, response curve and button remap, already validated. Nothing active = the pad is left alone.</summary>
public sealed record ControllerCorrections(double Deadzone, string Curve, IReadOnlyDictionary<string, string> Remap)
{
    public static ControllerCorrections None { get; } = new(0, ResponseCurves.Linear, new Dictionary<string, string>());
    public bool IsActive => Deadzone > 0 || Curve != ResponseCurves.Linear || Remap.Count > 0;

    /// <summary>Clamps the dead zone, drops unknown curves and remap entries that are unknown, not remappable or the identity.</summary>
    public static ControllerCorrections Of(double? deadzone, string? curve, IReadOnlyDictionary<string, string>? remap)
    {
        var r = (remap ?? new Dictionary<string, string>()).Where(kv => kv.Key != kv.Value && GamepadButtons.Remappable.Contains(kv.Key) && GamepadButtons.Remappable.Contains(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return new(ControllerEmulationModel.ClampDeadzone(deadzone), ResponseCurves.Normalize(curve), r);
    }
}

/// <summary>Per-game emulation as an Xbox pad: identities, dead zone limits and the environment that hides the real pads from SDL/Proton. Method: docs/controles.md.</summary>
public static class ControllerEmulationModel
{
    public const string Xbox360 = "xbox360", XboxOne = "xboxone";
    public const double MaxDeadzone = 0.5;

    public static IReadOnlyList<EmulationIdentity> Identities { get; } =
    [
        new(Xbox360, "Xbox 360", "Microsoft X-Box 360 pad", 0x045e, 0x028e),
        new(XboxOne, "Xbox Series", "Microsoft Xbox One Controller", 0x045e, 0x02ea),
    ];

    public static EmulationIdentity? Identity(string? id) => Identities.FirstOrDefault(i => i.Id == id);

    public static double ClampDeadzone(double? d) => d is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, MaxDeadzone) : 0;

    /// <summary>Whether a launch needs the virtual pad at all: an "Emular como" choice, or any correction (Xbox pads then go through it too).</summary>
    public static bool ShouldRun(string? emulateAs, ControllerCorrections c) => Identity(emulateAs) is not null || c.IsActive;

    /// <summary>
    /// The pads that go through a virtual pad and as what. Non-Xbox pads: only with an "Emular como" choice, as that identity. Xbox pads: only when a
    /// correction is active, with their own identity (a 360 stays a 360). "Original" with nothing to correct gives an empty plan.
    /// </summary>
    public static IReadOnlyList<(GamepadInfo Pad, EmulationIdentity Identity)> Plan(IEnumerable<GamepadInfo> pads, string? emulateAs, ControllerCorrections c)
    {
        var target = Identity(emulateAs); var o = new List<(GamepadInfo, EmulationIdentity)>();
        foreach (var p in pads)
        {
            if (p.Family != GamepadFamily.Xbox) { if (target is not null) o.Add((p, target)); }
            else if (c.IsActive) o.Add((p, new EmulationIdentity("original", p.Name, p.Name, p.Vid, p.Pid)));
        }
        return o;
    }

    /// <summary>Neutral name of a canonical button for the remap editor (Xbox letter and PlayStation symbol).</summary>
    public static string ButtonLabel(string b) => b switch
    {
        GamepadButtons.South => "A (✕)", GamepadButtons.East => "B (○)", GamepadButtons.West => "X (□)", GamepadButtons.North => "Y (△)",
        GamepadButtons.L1 => "LB (L1)", GamepadButtons.R1 => "RB (R1)", GamepadButtons.L3 => "L3", GamepadButtons.R3 => "R3", _ => b,
    };

    /// <summary>The remap with <paramref name="a"/> and <paramref name="b"/> swapped (both directions); swapping again undoes it. Never null.</summary>
    public static Dictionary<string, string> Swap(IReadOnlyDictionary<string, string>? current, string a, string b)
    {
        var r = new Dictionary<string, string>(current ?? new Dictionary<string, string>());
        if (r.GetValueOrDefault(a, a) == b && r.GetValueOrDefault(b, b) == a) { r.Remove(a); r.Remove(b); } else { r[a] = b; r[b] = a; }
        return r;
    }

    /// <summary>Short description of what is configured ("Xbox 360, botões remapeados, zona morta 12%, curva suave"), or null when nothing is.</summary>
    public static string? Summary(string? emulateAs, ControllerCorrections c)
    {
        var parts = new List<string>();
        if (Identity(emulateAs) is { } id) parts.Add(id.Label);
        if (c.Remap.Count > 0) parts.Add(L.T("botões remapeados"));
        if (c.Deadzone > 0) parts.Add(L.T($"zona morta {(int)Math.Round(c.Deadzone * 100)}%"));
        if (c.Curve != ResponseCurves.Linear) parts.Add(L.T($"curva {c.Curve}"));
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>The cover badge: only for a game the pipeline can run for (never Steam, where Steam Input rules) and with something configured. Returns the tooltip text.</summary>
    public static string? BadgeText(GameProfile? p, bool isSteam, bool? connected = null) =>
        p is null || isSteam || Summary(p.EmulateAs, p.Corrections) is not { } s ? null
        : L.T($"Controle configurado: {s}") + (connected is null ? "" : connected.Value ? L.T(" (controle conectado)") : L.T(" (nenhum controle conectado)"));

    /// <summary>
    /// The evdev grab hides the pad's event node only; SDL (and Proton through it) also reads hidraw. These two variables in the game's own
    /// environment make it ignore the real pads (vid/pid list) and skip HIDAPI, so it sees only the virtual Xbox pad. Empty list = no variables.
    /// </summary>
    /// <remarks>Xbox pads are left out: their virtual copy has the same ids and would be ignored too (xpad has no hidraw node; the grab hides the real one).</remarks>
    public static IReadOnlyList<KeyValuePair<string, string>> Environment(IEnumerable<GamepadInfo> pads)
    {
        var ids = pads.Where(p => p.Family != GamepadFamily.Xbox).Select(p => string.Create(CultureInfo.InvariantCulture, $"0x{p.Vid:x4}/0x{p.Pid:x4}")).Distinct().ToList();
        return ids.Count == 0 ? [] : [new("SDL_GAMECONTROLLER_IGNORE_DEVICES", string.Join(",", ids)), new("SDL_JOYSTICK_HIDAPI", "0")];
    }

    /// <summary>Shown (never run) when /dev/uinput is not writable: a udev rule giving the logged-in user access, as steam-devices does.</summary>
    public const string UinputAccessCommand =
        "echo 'KERNEL==\"uinput\", SUBSYSTEM==\"misc\", OPTIONS+=\"static_node=uinput\", TAG+=\"uaccess\"' | sudo tee /etc/udev/rules.d/60-ilmenyx-uinput.rules && sudo modprobe uinput && sudo udevadm control --reload-rules && sudo udevadm trigger";
}
