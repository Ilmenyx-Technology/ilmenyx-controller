// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Text.Json;

namespace Ilmenyx.Core;

/// <summary>What the Steam store says about controller support (appdetails controller_support). Absent = Unknown, which counts as "not accepted".</summary>
public enum StoreControllerSupport { Unknown, Partial, Full }

public enum CoverControllerReason { None, Accepts, Emulation, KeyboardMouse }

/// <summary>Rule of the controller icon on a game cover and of the library's "Controle" filter. Pure, so it is unit tested.</summary>
public static class ControllerCover
{
    /// <summary>First matching reason: the game accepts controllers (store or the user's switch), emulation is set, or the pad is mapped to keyboard/mouse.
    /// Emulation never counts for Steam games (Steam Input rules there).</summary>
    public static CoverControllerReason Reason(GameProfile? p, bool isSteam, StoreControllerSupport store) =>
        store != StoreControllerSupport.Unknown || p?.AcceptsController == true ? CoverControllerReason.Accepts
        : !isSteam && !string.IsNullOrEmpty(p?.EmulateAs) ? CoverControllerReason.Emulation
        : p?.KeyboardMouseMap is { Count: > 0 } ? CoverControllerReason.KeyboardMouse
        : CoverControllerReason.None;

    /// <summary>The icon shows only with a pad connected and a reason; the text is the reason (tooltip and accessible name). Null = hidden.</summary>
    public static string? BadgeText(GameProfile? p, bool isSteam, StoreControllerSupport store, bool padConnected) =>
        !padConnected ? null : Reason(p, isSteam, store) switch
        {
            CoverControllerReason.Accepts => L.T("Controle conectado · o jogo aceita controle"),
            CoverControllerReason.Emulation => L.T($"Controle conectado · emulação como {ControllerEmulationModel.Identity(p!.EmulateAs)?.Label ?? p.EmulateAs}"),
            CoverControllerReason.KeyboardMouse => L.T("Controle conectado · teclado e mouse pelo controle"),
            _ => null,
        };

    /// <summary>Same rule as the icon but without needing a connected pad (the "Controle" filter).</summary>
    public static bool Qualifies(GameProfile? p, bool isSteam, StoreControllerSupport store) => Reason(p, isSteam, store) != CoverControllerReason.None;

    /// <summary>appdetails answer (filters=controller_support) → store support; "full"/"partial" count, anything else or a bad JSON is Unknown.</summary>
    public static StoreControllerSupport ParseStore(string json, string appId)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(appId, out var app) || app.ValueKind != JsonValueKind.Object
                || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("controller_support", out var v) || v.ValueKind != JsonValueKind.String) return StoreControllerSupport.Unknown;
            return v.GetString()?.ToLowerInvariant() switch { "full" => StoreControllerSupport.Full, "partial" => StoreControllerSupport.Partial, _ => StoreControllerSupport.Unknown };
        }
        catch (JsonException) { return StoreControllerSupport.Unknown; }
    }
}
