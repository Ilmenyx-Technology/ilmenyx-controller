// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Lines of the panel that opens over the game, from top to bottom.</summary>
public enum PanelItem { Continue, Volume, Achievements, Controller, Sofa, CloseGame }

/// <summary>Pure rules of the in-game panel (what it lists, how the selection and the volume move, when a pad may start acting), so they are testable without a window.</summary>
public static class GamePanel
{
    public const int VolumeStep = 5;

    /// <summary>Only what exists now: no sound device, achievements, pad or couch mode means no line for it.</summary>
    public static IReadOnlyList<PanelItem> Items(bool volume, bool achievements, bool controller, bool sofa) =>
        Enum.GetValues<PanelItem>().Where(i => i switch { PanelItem.Volume => volume, PanelItem.Achievements => achievements, PanelItem.Controller => controller, PanelItem.Sofa => sofa, _ => true }).ToList();

    /// <summary>The next line that can be chosen in that direction; stays where it is at the ends.</summary>
    public static int Move(IReadOnlyList<bool> selectable, int index, int step)
    {
        for (int i = index + step; i >= 0 && i < selectable.Count; i += step) if (selectable[i]) return i;
        return index;
    }

    /// <summary>One step up or down, landing on multiples of <see cref="VolumeStep"/> and never outside 0 to 100.</summary>
    public static int StepVolume(int percent, int step) =>
        Math.Clamp(step > 0 ? (percent / VolumeStep + 1) * VolumeStep : ((percent + VolumeStep - 1) / VolumeStep - 1) * VolumeStep, 0, 100);

    /// <summary>Nothing the panel understands is pressed. A pad only starts acting after this: the player was pressing buttons and walking when it opened.</summary>
    public static bool Neutral(GamepadState s) =>
        !s.Buttons.Any(b => b is GamepadButtons.South or GamepadButtons.East or GamepadButtons.Guide or GamepadButtons.DPadUp or GamepadButtons.DPadDown or GamepadButtons.DPadLeft or GamepadButtons.DPadRight)
        && (s.DPadX ?? 0) == 0 && (s.DPadY ?? 0) == 0 && Math.Abs(s.LeftX ?? 0) < 0.5 && Math.Abs(s.LeftY ?? 0) < 0.5;

    /// <summary>"há 20 minutos", "há 3 dias"; a date from 30 days on.</summary>
    public static string Ago(DateTimeOffset at, DateTimeOffset now)
    {
        var age = now - at;
        return age.TotalMinutes < 1 ? L.T("agora há pouco") : age.TotalMinutes < 2 ? L.T("há 1 minuto") : age.TotalHours < 1 ? L.T($"há {(int)age.TotalMinutes} minutos")
            : age.TotalHours < 2 ? L.T("há 1 hora") : age.TotalDays < 1 ? L.T($"há {(int)age.TotalHours} horas")
            : age.TotalDays < 2 ? L.T("há 1 dia") : age.TotalDays < 30 ? L.T($"há {(int)age.TotalDays} dias") : L.T($"em {at.ToLocalTime():dd/MM/yyyy}");
    }
}
