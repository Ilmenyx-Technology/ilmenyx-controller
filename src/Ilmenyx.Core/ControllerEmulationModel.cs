// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;

namespace Ilmenyx.Core;

/// <summary>What the virtual pad announces itself as (the real xpad names and USB ids).</summary>
public sealed record EmulationIdentity(string Id, string Label, string Name, int Vid, int Pid);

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

    /// <summary>
    /// The evdev grab hides the pad's event node only; SDL (and Proton through it) also reads hidraw. These two variables in the game's own
    /// environment make it ignore the real pads (vid/pid list) and skip HIDAPI, so it sees only the virtual Xbox pad. Empty list = no variables.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Environment(IEnumerable<GamepadInfo> pads)
    {
        var ids = pads.Select(p => string.Create(CultureInfo.InvariantCulture, $"0x{p.Vid:x4}/0x{p.Pid:x4}")).Distinct().ToList();
        return ids.Count == 0 ? [] : [new("SDL_GAMECONTROLLER_IGNORE_DEVICES", string.Join(",", ids)), new("SDL_JOYSTICK_HIDAPI", "0")];
    }

    /// <summary>Shown (never run) when /dev/uinput is not writable: a udev rule giving the logged-in user access, as steam-devices does.</summary>
    public const string UinputAccessCommand =
        "echo 'KERNEL==\"uinput\", SUBSYSTEM==\"misc\", OPTIONS+=\"static_node=uinput\", TAG+=\"uaccess\"' | sudo tee /etc/udev/rules.d/60-ilmenyx-uinput.rules && sudo modprobe uinput && sudo udevadm control --reload-rules && sudo udevadm trigger";
}
