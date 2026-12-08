// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.Net.Http;

namespace Ilmenyx.Core;

/// <summary>
/// Looks a game's controller support up in order: Steam store (only with an AppID), then GOG catalog (exact title). Each source has its own
/// breaker for the session: an error (offline, 403, 429, bad size) or <see cref="MaxNetworkQueries"/> network calls switch only that source off.
/// Unknown everywhere = Unknown (not accepted). The sources are delegates, so tests never touch the network.
/// </summary>
public sealed class ControllerSupportFinder(
    Func<string, CancellationToken, Task<(StoreControllerSupport Support, bool FromCache)>> steam,
    Func<string, CancellationToken, Task<(StoreControllerSupport Support, bool FromCache)>> gog,
    int maxNetworkQueries = 300)
{
    public int MaxNetworkQueries { get; } = maxNetworkQueries;
    private bool steamOff, gogOff;
    private int steamNet, gogNet;
    public bool SteamOff => steamOff;
    public bool GogOff => gogOff;
    /// <summary>Both sources are off: nothing more can be asked this session.</summary>
    public bool Exhausted => steamOff && gogOff;

    /// <summary>Same game = same key: the AppID when there is one, else the folded title (a rename changes the key).</summary>
    public static string Identity(string? appId, string name) => appId is { Length: > 0 } ? "steam:" + appId : "name:" + ControllerCover.NormalizeTitle(name);

    public static bool IsAppId(string? id) => id is { Length: > 0 and <= 12 } && id.All(char.IsAsciiDigit);

    /// <summary>NetworkUsed = at least one request left the machine (the caller waits between those).</summary>
    public async Task<(ControllerInfo Info, bool NetworkUsed)> FindAsync(string? appId, string name, CancellationToken ct)
    {
        bool net = false;
        if (!steamOff && IsAppId(appId))
        {
            var r = await TryAsync(steam, appId!, ct);
            if (r is { } v)
            {
                if (!v.FromCache) { net = true; if (++steamNet >= MaxNetworkQueries) steamOff = true; }
                if (v.Support != StoreControllerSupport.Unknown) return (new(v.Support, ControllerSource.Steam), net);
            }
            else steamOff = true;
        }
        if (!gogOff && name.Trim().Length > 0)
        {
            var r = await TryAsync(gog, name, ct);
            if (r is { } v)
            {
                if (!v.FromCache) { net = true; if (++gogNet >= MaxNetworkQueries) gogOff = true; }
                if (v.Support != StoreControllerSupport.Unknown) return (new(v.Support, ControllerSource.Gog), net);
            }
            else gogOff = true;
        }
        return (ControllerInfo.Unknown, net);
    }

    private static async Task<(StoreControllerSupport Support, bool FromCache)?> TryAsync(Func<string, CancellationToken, Task<(StoreControllerSupport, bool)>> source, string arg, CancellationToken ct)
    {
        try { return await source(arg, ct); }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or ArgumentException || e is TaskCanceledException && !ct.IsCancellationRequested) { return null; }
    }
}
