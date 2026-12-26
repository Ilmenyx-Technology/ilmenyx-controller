// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ilmenyx.Core;

/// <summary>What the Steam store says about controller support (appdetails controller_support). Absent = Unknown, which counts as "not accepted".</summary>
public enum StoreControllerSupport { Unknown, Partial, Full }

/// <summary>Who answered: the Steam store (by AppID) or GOG's catalog (by exact title). None = nobody knows (counts as "not accepted").</summary>
public enum ControllerSource { None, Steam, Gog }

public sealed record ControllerInfo(StoreControllerSupport Support, ControllerSource Source)
{
    public static readonly ControllerInfo Unknown = new(StoreControllerSupport.Unknown, ControllerSource.None);
}

public enum CoverControllerReason { None, Accepts, Emulation, KeyboardMouse }

/// <summary>Rule of the controller icon on a game cover and of the library's "Controle" filter. Pure, so it is unit tested.</summary>
public static class ControllerCover
{
    /// <summary>First matching reason: the game accepts controllers (store or the user's switch), emulation is set, or the pad is mapped to keyboard/mouse.
    /// Emulation never counts for Steam games (Steam Input rules there).</summary>
    public static CoverControllerReason Reason(GameProfile? p, bool isSteam, StoreControllerSupport store) =>
        store != StoreControllerSupport.Unknown || p?.AcceptsController == true ? CoverControllerReason.Accepts
        : !isSteam && !string.IsNullOrEmpty(p?.EmulateAs) ? CoverControllerReason.Emulation
        : p?.KeyboardMouseOn == true ? CoverControllerReason.KeyboardMouse
        : CoverControllerReason.None;

    /// <summary>The icon shows only with a pad connected and a reason; the text is the reason (tooltip and accessible name). Null = hidden.</summary>
    public static string? BadgeText(GameProfile? p, bool isSteam, StoreControllerSupport store, bool padConnected, ControllerSource source = ControllerSource.None) =>
        !padConnected ? null : Reason(p, isSteam, store) switch
        {
            CoverControllerReason.Accepts => L.T("Controle conectado · o jogo aceita controle") + (SourceLabel(p, store, source) is { } why ? "\n" + why : ""),
            CoverControllerReason.Emulation => L.T($"Controle conectado · emulação como {ControllerEmulationModel.Identity(p!.EmulateAs)?.Label ?? p.EmulateAs}"),
            CoverControllerReason.KeyboardMouse => L.T("Controle conectado · teclado e mouse pelo controle"),
            _ => null,
        };

    /// <summary>Where "accepts" comes from, for the tooltip and the Controle card: the user's own mark prevails, then the source that answered. Null = no accepts.</summary>
    public static string? SourceLabel(GameProfile? p, StoreControllerSupport store, ControllerSource source) =>
        p?.AcceptsController == true ? L.T("Você marcou")
        : store == StoreControllerSupport.Unknown || source == ControllerSource.None ? null
        : source == ControllerSource.Gog ? L.T("Segundo a GOG") : L.T("Segundo a loja da Steam");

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

    /// <summary>Title folded for an exact match: no accents, lower case, letters and digits only ("Hollow Knight: Silksong" = "hollow knight silksong").</summary>
    public static string NormalizeTitle(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>GOG catalog answer → Full ("accepts") when a product whose title equals <paramref name="name"/> lists the controller_support feature; otherwise (no title match, no feature, bad JSON) Unknown.
    /// GOG's feature is yes/no, so there is no Partial.</summary>
    public static StoreControllerSupport ParseGog(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("products", out var list) || list.ValueKind != JsonValueKind.Array) return StoreControllerSupport.Unknown;
            string want = NormalizeTitle(name);
            foreach (var p in list.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("title", out var t) || t.ValueKind != JsonValueKind.String || NormalizeTitle(t.GetString()!) != want) continue;
                if (p.TryGetProperty("features", out var f) && f.ValueKind == JsonValueKind.Array
                    && f.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("slug", out var sl) && sl.ValueKind == JsonValueKind.String && sl.GetString() == "controller_support"))
                    return StoreControllerSupport.Full;
            }
            return StoreControllerSupport.Unknown;
        }
        catch (JsonException) { return StoreControllerSupport.Unknown; }
    }
}
