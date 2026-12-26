// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
namespace Ilmenyx.Core;

/// <summary>What the games pages need from a platform's library: the installed games and the Steam folders (for covers and achievements).</summary>
public interface IGameLibrary
{
    Task<IReadOnlyList<LibGame>> ScanAsync(IEnumerable<CustomGame> custom, CancellationToken ct = default);
    IReadOnlyList<string> SteamRoots();
}
