// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>Custom controller names: stored in the settings by the stable pad id (<see cref="GamepadInfo.Id"/>: uniq, else vid:pid:phys) and applied where the pads are listed, so every screen shows the same name.</summary>
public static class ControllerNames
{
    public const int MaxLength = 40;

    /// <summary>Trimmed name without control characters, at most <see cref="MaxLength"/> characters; null when nothing is left (which restores the original name).</summary>
    public static string? Clean(string? text)
    {
        if (text is null) return null;
        var t = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (t.Length > MaxLength) t = t[..MaxLength].TrimEnd();
        return t.Length == 0 ? null : t;
    }

    public static GamepadInfo Apply(GamepadInfo g, IReadOnlyDictionary<string, string>? names) => names is not null && names.TryGetValue(g.Id, out var n) && Clean(n) is { } c ? g with { Name = c } : g;
}
