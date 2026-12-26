// SPDX-License-Identifier: MIT AND PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Gustavo (GustavoReset)
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// New Ilmenyx additions, adapted from the profile model and argument builder of the original GameLauncher/AppSettings (MIT, see NOTICE): see LICENSING.md.
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ilmenyx.Core;

/// <summary>Program opened before the game and optionally closed with it. Started without a shell.</summary>
public sealed class HelperProgram
{
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public bool CloseWithGame { get; set; } = true;
    /// <summary>Fields this version does not know (written by a newer one): kept as they are on the next save, so an older Ilmenyx never drops them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
    public string Display => System.IO.Path.GetFileName(Path) + (string.IsNullOrWhiteSpace(Args) ? "" : " " + Args);
}

/// <summary>Per-game profile. Linux: performance power profile, PRIME offload, GameMode, MangoHud, graphics arguments and helper programs.</summary>
public sealed class GameProfile
{
    public bool HighPerfPlan { get; set; }
    public bool GpuHigh { get; set; }
    public bool GameMode { get; set; }
    public bool MangoHud { get; set; }
    /// <summary>Measure the FPS of each session without showing anything: when MangoHud is not ticked, the launcher injects it with a hidden overlay
    /// (config of its own, log only). On by default; off for games with anti-cheat or that do not accept MangoHud. Steam and store games are not injected.
    /// Windows: read from outside the game, for every game, once the user allows it (WindowsFpsPermission).</summary>
    public bool MeasureFps { get; set; } = true;
    public string? ExePath { get; set; }
    public string WinMode { get; set; } = "default";   // default | full | borderless | window
    public string Res { get; set; } = "default";       // default | 1280x720 | 1920x1080 | 2560x1440 | 3840x2160
    public int Hz { get; set; }                        // 0 = do not set
    public string Style { get; set; } = "source";      // source | unity | unreal
    /// <summary>The user picked <see cref="Style"/> himself. Without it (and with "source", the default) the launcher guesses the engine of the game, see <see cref="GameLaunchOptions.WithAutoStyle"/>. Profiles that already hold unity/unreal count as chosen.</summary>
    public bool StyleChosen { get; set; }
    public string Extra { get; set; } = "";
    /// <summary>Steam AppID of a Windows game run with Proton outside Steam (umu GAMEID umu-&lt;id&gt;, so the known per-game fixes apply). Digits only; null = generic.</summary>
    public string? ProtonGameId { get; set; }
    /// <summary>Proton or Wine a Windows game runs with: null = automatic (umu's UMU-Proton), "GE-Proton" = latest GE-Proton (umu
    /// downloads it), or the full path of a Proton build or of a plain Wine folder.</summary>
    public string? Runner { get; set; }
    /// <summary>Wine prefix (the game's "C:" drive) chosen by the user, full path; null = one per game under ilmenyx/prefixes.</summary>
    public string? WinePrefix { get; set; }
    /// <summary>
    /// Full-screen freeze guard (default on): with PRIME on a hybrid notebook, a Proton game in exclusive full screen without vsync made
    /// the X server freeze for good (Intel modesetting "async flip" bug, Dell 7460, 2026-11-07). Forcing vsync in DXVK avoided it.
    /// </summary>
    public bool FullscreenGuard { get; set; } = true;
    /// <summary>Graphics quality the user says they use inside the game ("" = not informed; Baixo | Médio | Alto | Ultra). Not applied to
    /// the game: it is recorded with each measured session so the FPS page can compare the measurement with an estimate at the same settings.</summary>
    public string GfxPreset { get; set; } = "";
    /// <summary>Upscaling the user says they use inside the game ("" = not informed; Native | Quality | Performance). Not applied either.</summary>
    public string GfxUpscaling { get; set; } = "";
    /// <summary>Experimental, off by default: PROTON_ENABLE_WAYLAND=1 (GE/UMU-Proton 10+, Wayland session only). See <see cref="GameExtras"/>.</summary>
    public bool ProtonWayland { get; set; }
    /// <summary>Experimental, off by default: NVIDIA Reflex availability through NVAPI (NVIDIA proprietary driver only). See <see cref="GameExtras"/>.</summary>
    public bool LowLatency { get; set; }
    /// <summary>Per-game controller emulation, only while the game opened by Ilmenyx runs: null = original pad, "xbox360" or "xboxone". See <see cref="ControllerEmulationModel"/>.</summary>
    public string? EmulateAs { get; set; }
    /// <summary>Radial dead zone (0..0.5) applied to both sticks of the emulated pad; null = none (the pad's own).</summary>
    public double? ControllerDeadzone { get; set; }
    /// <summary>Response curve of both sticks: null/"linear", "suave" or "agressiva". Applied after the dead zone, in the virtual pad.</summary>
    public string? ResponseCurve { get; set; }
    /// <summary>Button remap: the pad's button (key) reaches the game as another one (value); canonical names of <see cref="GamepadButtons"/>. Null or empty = none.</summary>
    public Dictionary<string, string>? ButtonRemap { get; set; }
    /// <summary>The user says this game accepts controllers (the switch for non-Steam games, or for a Steam game whose store page does not say). See <see cref="ControllerCover"/>.</summary>
    public bool AcceptsController { get; set; }
    /// <summary>"Controller as keyboard/mouse" is on for this game (non-Steam, opened by Ilmenyx). Wins over "Emular como". See <see cref="KeyboardMouseConfig"/>.</summary>
    public bool KeyboardMouseOn { get; set; }
    /// <summary>The mapping (pad input → text, see <see cref="KeyboardMouseConfig.Parse"/>): LeftStick/RightStick/DPad modes and button → key or mouse button. Null or empty = blank.</summary>
    public Dictionary<string, string>? KeyboardMouseMap { get; set; }
    /// <summary>The corrections of this profile, normalized. See <see cref="ControllerCorrections"/>.</summary>
    [JsonIgnore] public ControllerCorrections Corrections => ControllerCorrections.Of(ControllerDeadzone, ResponseCurve, ButtonRemap);
    /// <summary>Variables of this launch only (never saved): set by the launcher after the profile copy, e.g. the controller hiding of an emulated session.</summary>
    [JsonIgnore] public IReadOnlyList<KeyValuePair<string, string>>? SessionEnvironment { get; set; }
    public List<HelperProgram> Helpers { get; set; } = [];
    /// <summary>Files and folders Ilmenyx created next to a game's Steam emulator (steam_settings/achievements.json...), so "Desfazer" removes only those.</summary>
    public List<string> AchievementFixFiles { get; set; } = [];
    /// <summary>Windows only, off by default: before each launch Ilmenyx sets the engine's own screen mode to fullscreen window (borderless), so its achievement toast can show over the game.</summary>
    public bool BorderlessNotices { get; set; }
    /// <summary>What <see cref="BorderlessNotices"/> changed (old values, see BorderlessMode), so unchecking restores them exactly.</summary>
    public List<string> BorderlessUndo { get; set; } = [];
    /// <summary>Image chosen by the user for the library: a copy inside the app cache (never the user's original file). See <see cref="GameCovers.Of"/>.</summary>
    public string? CoverPath { get; set; }
    /// <summary>Image chosen for the banner. Null: the banner follows <see cref="CoverPath"/> (one image for both, as older versions saved it); empty: nothing chosen, default art.</summary>
    public string? BannerPath { get; set; }
    /// <summary>Steam AppID found by name only to fetch the cover of a manual game that is not a .exe (Proton settings stay .exe-only).</summary>
    public string? ArtSteamId { get; set; }
    /// <summary>Steam IDs the user refused at "Você quis dizer…?" for this game; never suggested again (cleared when the game is renamed).</summary>
    public List<string> RejectedSteamIds { get; set; } = [];
    /// <summary>When the game was last opened by Ilmenyx (start of the session it followed). Games opened outside Ilmenyx are not counted.</summary>
    public DateTimeOffset? LastPlayed { get; set; }
    /// <summary>Seconds of play Ilmenyx saw: from the game's process appearing until Ilmenyx stopped following it. Games opened outside Ilmenyx are not counted.</summary>
    public double PlayedSeconds { get; set; }
    /// <summary>Records one session Ilmenyx followed: <paramref name="started"/> becomes the last played time and the seconds are added to the total.</summary>
    public void RecordPlay(DateTimeOffset started, double seconds)
    {
        LastPlayed = started;
        if (double.IsFinite(seconds) && seconds > 0) PlayedSeconds += seconds;
    }
    /// <summary>Fields this version does not know (written by a newer one): kept as they are on the next save, so an older Ilmenyx never drops them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
    /// <summary>Independent copy: a launch keeps the profile as it was when the game opened, whatever the user changes while it runs.</summary>
    public GameProfile Clone() => System.Text.Json.JsonSerializer.Deserialize<GameProfile>(System.Text.Json.JsonSerializer.Serialize(this))!;
}

/// <summary>Manually added executable (ELF, script, AppImage).</summary>
public sealed class CustomGame
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string Args { get; set; } = "";
    /// <summary>Fields this version does not know (written by a newer one): kept as they are on the next save, so an older Ilmenyx never drops them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
}

/// <param name="Kind">What the game is, when the store name alone says too little (e.g. "Linux · Flatpak").</param>
/// <param name="Icon">Icon name of the menu entry (Linux games), for the library when there is no artwork.</param>
public sealed record LibGame(string Store, string Id, string Name, string InstallDir, string? ExePath = null, string? LaunchUri = null, string Args = "", string? Kind = null, string? Icon = null)
{
    public string Key => Store + ":" + Id;
    public string Subtitle => Kind ?? (IsWindowsManual ? OperatingSystem.IsWindows() ? "Windows" : "Windows · Proton" : Store);
    /// <summary>A manually added Windows program (.exe): Ilmenyx runs it with Proton (umu-launcher).</summary>
    public bool IsWindowsManual => Store == "Manual" && (ExePath ?? Id).EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    public bool IsSteam => Store == "Steam";
}

public static class GameLaunchOptions
{
    private static readonly Regex Resolution = new(@"^(\d{3,5})x(\d{3,5})\z", RegexOptions.CultureInvariant);
    public static readonly string[] WinModes = ["default", "full", "borderless", "window"];
    public static readonly string[] Styles = ["source", "unity", "unreal"];

    public static bool StyleIsExplicit(GameProfile p) => p.StyleChosen || p.Style is not ("source" or null or "");

    /// <summary>"Unreal"/"Unity" (the detector's engine name) as a style id; null for anything else.</summary>
    public static string? StyleOfEngine(string? engine) => engine switch { "Unreal" => "unreal", "Unity" => "unity", _ => null };

    /// <summary>The profile as it launches: when the user did not choose a style, the guessed one ("none" = engine with no known resolution/window arguments; null/"source" keep the default). An explicit choice always wins.</summary>
    public static GameProfile WithAutoStyle(GameProfile p, string? auto)
    {
        if (StyleIsExplicit(p) || auto is not ("unity" or "unreal" or "none")) return p;
        var c = p.Clone(); c.Style = auto; return c;
    }

    /// <summary>Graphics arguments of the profile in the style of the chosen engine (same logic as the original BuildArgs).</summary>
    public static string BuildArgs(GameProfile p)
    {
        var a = new List<string>(); int w = 0, h = 0;
        var m = Resolution.Match(p.Res ?? "");
        if (m.Success) { w = int.Parse(m.Groups[1].Value); h = int.Parse(m.Groups[2].Value); }
        switch (p.Style)
        {
            case "none": break; // engine without a known command-line format: only the user's own extra arguments
            case "unity":
                if (p.WinMode == "full") a.Add("-screen-fullscreen 1"); else if (p.WinMode == "window") a.Add("-screen-fullscreen 0"); else if (p.WinMode == "borderless") a.Add("-popupwindow");
                if (w > 0) a.Add($"-screen-width {w} -screen-height {h}");
                break;
            case "unreal":
                if (p.WinMode == "full") a.Add("-fullscreen"); else if (p.WinMode is "window" or "borderless") a.Add("-windowed");
                if (w > 0) a.Add($"-ResX={w} -ResY={h}");
                break;
            default:
                if (p.WinMode == "full") a.Add("-fullscreen"); else if (p.WinMode == "window") a.Add("-windowed"); else if (p.WinMode == "borderless") a.Add("-windowed -noborder");
                if (w > 0) a.Add($"-w {w} -h {h}");
                if (p.Hz > 0) a.Add($"-freq {p.Hz}");
                break;
        }
        if (!string.IsNullOrWhiteSpace(p.Extra)) a.Add(p.Extra.Trim());
        return string.Join(" ", a);
    }

    /// <summary>Environment variables selecting the discrete GPU through PRIME render offload (NVIDIA proprietary or Mesa).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> GpuEnvironment(string vendor) => vendor switch
    {
        "NVIDIA" => [new("__NV_PRIME_RENDER_OFFLOAD", "1"), new("__GLX_VENDOR_LIBRARY_NAME", "nvidia"), new("__VK_LAYER_NV_optimus", "NVIDIA_only")],
        "AMD" or "Intel" or "NVIDIA-Mesa" or "" => [new("DRI_PRIME", "1")], // NVIDIA-Mesa: NVIDIA GPU driven by nouveau/NVK
        _ => []
    };

    public const string GuardVariable = "DXVK_CONFIG", GuardValue = "dxgi.syncInterval = 1; d3d9.presentInterval = 1";

    /// <summary>The full-screen freeze guard is used when the game renders on the NVIDIA GPU through PRIME (hybrid notebook) and the user kept it on.</summary>
    public static bool GuardApplies(GameProfile p, string gpuVendor) => p.FullscreenGuard && p.GpuHigh && gpuVendor == "NVIDIA";

    /// <summary>Launch options for Steam: <c>ENV=… wrappers %command% args</c>. No shell metacharacters beyond what the user typed in Extra.</summary>
    /// <summary>Whether Steam's current launch options (null = none) differ from the wanted ones, ignoring surrounding and repeated spaces.</summary>
    public static bool SteamOptionsDiffer(string wanted, string? current) =>
        !string.Equals(string.Join(' ', wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries)), string.Join(' ', (current ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);

    public static string BuildSteamOptions(GameProfile p, string gpuVendor, string? mangoConfig = null, ExtrasContext? extras = null)
    {
        var parts = new List<string>();
        if (p.GpuHigh) parts.AddRange(GpuEnvironment(gpuVendor).Select(kv => $"{kv.Key}={kv.Value}"));
        if (GuardApplies(p, gpuVendor)) parts.Add(GuardVariable + "=" + ShellQuote(GuardValue)); // only Proton/DXVK reads it; native games ignore it
        if (p.MangoHud && mangoConfig is not null) parts.Add("MANGOHUD_CONFIGFILE=" + ShellQuote(mangoConfig));
        // Experimental extras: only those that apply here and do not conflict with the rest of the line (same table as Compatibilidade).
        if (extras is not null) parts.AddRange(GameExtras.Resolve(p, extras, OwnPieces(p, gpuVendor)).SelectMany(c => c.Pieces));
        if (p.MangoHud) parts.Add("mangohud");
        if (p.GameMode) parts.Add("gamemoderun");
        string args = BuildArgs(p);
        if (parts.Count == 0 && args.Length == 0) return "";
        parts.Add("%command%"); if (args.Length > 0) parts.Add(args);
        return string.Join(" ", parts);
    }

    /// <summary>Steam launch options on Windows: graphics and extra arguments only; variables, wrappers and Proton options are Linux-only.</summary>
    public static string BuildWindowsSteamOptions(GameProfile p) => BuildArgs(p) is { Length: > 0 } args ? "%command% " + args : "";

    /// <summary>The profile's own launch pieces (variables unquoted, wrappers, arguments), for the extras' conflict check.</summary>
    public static IReadOnlyList<string> OwnPieces(GameProfile p, string gpuVendor)
    {
        var list = new List<string>();
        if (p.GpuHigh) list.AddRange(GpuEnvironment(gpuVendor).Select(kv => $"{kv.Key}={kv.Value}"));
        if (GuardApplies(p, gpuVendor)) list.Add(GuardVariable + "=" + GuardValue);
        if (p.MangoHud) list.Add("mangohud");
        if (p.GameMode) list.Add("gamemoderun");
        try { list.AddRange(SplitArguments(BuildArgs(p))); } catch (FormatException) { }
        return list;
    }

    /// <summary>Single-quotes a value for the shell Steam uses to run launch options; plain safe paths stay unquoted.</summary>
    public static string ShellQuote(string value) =>
        value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || c is '/' or '.' or '_' or '-' or '+' or ':' or '@' or ',') ? value : "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>Splits an argument string like a minimal shell would (quotes and backslash escapes only; no expansion). Throws on unterminated quotes.</summary>
    public static IReadOnlyList<string> SplitArguments(string text)
    {
        var result = new List<string>(); var cur = new System.Text.StringBuilder(); char quote = '\0'; bool any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; else if (c == '\\' && quote == '"' && i + 1 < text.Length && text[i + 1] is '"' or '\\') cur.Append(text[++i]); else cur.Append(c); }
            else if (c is '"' or '\'') { quote = c; any = true; }
            else if (c == '\\' && i + 1 < text.Length) { cur.Append(text[++i]); any = true; }
            else if (char.IsWhiteSpace(c)) { if (any || cur.Length > 0) { result.Add(cur.ToString()); cur.Clear(); any = false; } }
            else { cur.Append(c); any = true; }
        }
        if (quote != '\0') throw new FormatException(L.T("Aspas sem fechamento nos argumentos."));
        if (any || cur.Length > 0) result.Add(cur.ToString());
        return result;
    }
}

/// <summary>User settings (game profiles, manual games, later overlay and benchmark history) in one JSON file, written atomically.</summary>
/// <summary>One finished benchmark kept in the local history; <see cref="Score"/> is experimental and not comparable with Windows.</summary>
public sealed record BenchRunEntry(DateTimeOffset At, string Kind, string Summary, double? Score)
{
    public const int MaxEntries = 50;
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
}

/// <summary>
/// Summary of one game session measured on this PC (Launcher: MangoHud on Linux, the frames Windows reports on Windows). Only the game name from the library, the
/// date, FPS figures, duration, the GPU name MangoHud logged and the profile resolution are kept; nothing leaves the PC.
/// </summary>
/// <see cref="Preset"/> (Baixo/Médio/Alto/Ultra) and <see cref="Upscaling"/> (Native/Quality/Performance) are what the user said they use in
/// that game (Jogos page, profile); null = not informed. Only sessions with a known preset feed the personal correction factor.
/// <param name="P10Fps">Sessions from the practice method (see <see cref="MangoHudPlay"/>) also keep the range of the 1 s windows (P10 to P90), the
/// seconds that counted (<see cref="ValidSeconds"/>; null = old simple-average session, which the library no longer shows), the loading stutters
/// left out (<see cref="Stalls"/>) and, when the quality has no preset, a short note ("Unity nível 2"). AvgFps is then the typical FPS (median of the windows).</param>
/// <param name="CappedAt">FPS limit the session sat on (vsync at the screen's rate, or the game's own limit): the PC may do more, so the
/// session is a lower bound and does not adjust the estimate.</param>
public sealed record FpsSession(string Game, DateTimeOffset At, double AvgFps, double Low1Fps, double DurationSeconds, string? Gpu, string? Resolution,
    string? Preset = null, string? Upscaling = null, double? CappedAt = null,
    double? P10Fps = null, double? P90Fps = null, double? ValidSeconds = null, int? Stalls = null, string? QualityNote = null)
{
    public const int MaxEntries = 50;
    public const double MinSeconds = 30;
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }
    public bool IsValid => DurationSeconds >= MinSeconds && double.IsFinite(AvgFps) && AvgFps > 0 && AvgFps < 10000 && Game is { Length: > 0 };
}

public sealed class IlmenyxSettings
{
    public Dictionary<string, GameProfile> GameProfiles { get; set; } = [];
    public List<CustomGame> CustomGames { get; set; } = [];
    /// <summary>LibGame.Key of games the user hid from the library (nothing is removed; profiles stay).</summary>
    public List<string> HiddenGames { get; set; } = [];
    /// <summary>The user's lists of games; read them through <see cref="GameCollections"/>, which adds the fixed ones that are still empty.</summary>
    public List<GameCollection> Collections { get; set; } = [];
    /// <summary>Folder for the temporary Windows of "Instalar jogo de Windows" (null = the default in ~/.local/share/ilmenyx).</summary>
    public string? InstallerTempFolder { get; set; }
    /// <summary>Original values of user-level tweaks before the first change ("&lt;absent&gt;" = unknown), so "Restaurar originais" can undo them.</summary>
    public Dictionary<string, string?> TweakBackup { get; set; } = [];
    // "HowManyFpsKey" (the HowManyFPS API key, removed on 2026-11-08) is the one unknown key that is deliberately dropped on load (a retired secret).
    /// <summary>Local benchmark history (newest first, at most <see cref="BenchRunEntry.MaxEntries"/>). Never sent anywhere.</summary>
    public List<BenchRunEntry> BenchRuns { get; set; } = [];
    /// <summary>Overlay items (null = defaults), corner (top-left, top-right, bottom-left, bottom-right) and text scale.</summary>
    public List<string>? OverlayItems { get; set; }
    public string OverlayCorner { get; set; } = "top-left";
    public double OverlayScale { get; set; } = 1.0;
    /// <summary>Interface language chosen in the header ("pt-BR", "en", "es"); null = follow the system. Applied at startup (see <see cref="L.Resolve"/>).</summary>
    public string? Language { get; set; }
    /// <summary>Light theme (the default is dark). Applied at startup and when toggled.</summary>
    public bool ThemeLight { get; set; }
    /// <summary>Toast when a removable drive or USB device appears or disappears (local polling only).</summary>
    public bool DeviceToasts { get; set; } = true;
    /// <summary>Minimizing hides the window to the notification area (tray icon), when the desktop has one. Off by default.</summary>
    public bool MinimizeToTray { get; set; }
    /// <summary>System notification when the CPU stays above <see cref="TempAlertC"/> (see <see cref="TemperatureAlert"/>). Off by default.</summary>
    public bool TempAlerts { get; set; }
    /// <summary>Notice when a connected controller's battery drops to 15% and 5% (see <see cref="BatteryAlertTracker"/>). On by default.</summary>
    public bool ControllerBatteryAlerts { get; set; } = true;
    /// <summary>Controller hotkey ("off", "guide-start", "hold-guide"); null = never chosen, see <see cref="HotkeyModes.Saved"/>. Files from before the null say "off" either way, and that is respected.</summary>
    public string? ControllerHotkey { get; set; }
    /// <summary>Names the user gave to controllers, by <see cref="GamepadInfo.Id"/> (vid:pid:uniq, or vid:pid:phys when the pad has no uniq). See <see cref="ControllerNames"/>.</summary>
    public Dictionary<string, string> ControllerNames { get; set; } = [];
    public int TempAlertC { get; set; } = TemperatureAlert.DefaultLimit;
    /// <summary>Check GitHub for a newer version once a day: null = not asked yet, then the user's answer. See <see cref="ReleaseCheck"/>.</summary>
    public bool? UpdateCheck { get; set; }
    public DateTimeOffset? UpdateCheckedAt { get; set; }
    /// <summary>Tag of the newest release found by the last check (shown in the sidebar until the app is updated) and the one already notified.</summary>
    public string? UpdateLatestTag { get; set; }
    public string? UpdateNotifiedTag { get; set; }
    /// <summary>The first-run screen that offers every blocked sensor fix at once was already shown (accepted or not); later fixes stay in the sidebar button.</summary>
    /// <summary>Overview in simple mode ("Seu PC agora": four cards and the open apps); null = never chosen, which means simple.</summary>
    public bool? SimpleOverview { get; set; }
    public bool PermissionsAsked { get; set; }
    /// <summary>The first-run welcome dialog that offers the guided tour was already shown (accepted or not); the tour stays in Ajuda › Refazer o tour.</summary>
    public bool TourOffered { get; set; }
    /// <summary>FPS measured in game sessions started by the Launcher with MangoHud (newest first, at most <see cref="FpsSession.MaxEntries"/>). Never sent anywhere.</summary>
    public List<FpsSession> FpsSessions { get; set; } = [];
    /// <summary>Fields this version does not know (written by a newer one): kept as they are on the next save, so an older Ilmenyx never drops them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? UnknownFields { get; set; }

    public void AddFpsSession(FpsSession session)
    {
        if (!session.IsValid) return;
        FpsSessions.Insert(0, session);
        if (FpsSessions.Count > FpsSession.MaxEntries) FpsSessions.RemoveRange(FpsSession.MaxEntries, FpsSessions.Count - FpsSession.MaxEntries);
    }

    public void AddBenchRun(BenchRunEntry entry)
    {
        BenchRuns.Insert(0, entry);
        if (BenchRuns.Count > BenchRunEntry.MaxEntries) BenchRuns.RemoveRange(BenchRunEntry.MaxEntries, BenchRuns.Count - BenchRunEntry.MaxEntries);
    }

    /// <summary>Reads the file (missing, too large or corrupt = defaults). Use it for reads; write with <see cref="Update"/>.</summary>
    public static IlmenyxSettings Load(string path) => LoadCore(path, out _, out _);

    private static IlmenyxSettings LoadCore(string path, out bool corrupt, out Exception? unreadable)
    {
        corrupt = false; unreadable = null;
        try
        {
            if (!File.Exists(path)) return new();
            if (new FileInfo(path).Length < 4 << 20 && JsonSerializer.Deserialize<IlmenyxSettings>(File.ReadAllText(path)) is { } loaded)
            {
                loaded.UnknownFields?.Remove("HowManyFpsKey");
                loaded.GameProfiles ??= []; loaded.ControllerNames ??= []; loaded.CustomGames ??= []; loaded.HiddenGames ??= []; loaded.TweakBackup ??= []; loaded.BenchRuns ??= []; loaded.Collections = GameCollections.Clean(loaded.Collections!); // hand-edited files ("x": null)
                loaded.FpsSessions = (loaded.FpsSessions ?? []).Where(x => x is not null && x.IsValid).Take(FpsSession.MaxEntries).ToList();
                return loaded;
            }
            corrupt = true;
        }
        catch (JsonException) { corrupt = true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable = e; }
        return new();
    }

    /// <summary>Writes this whole copy over the file. Kept for compatibility: it overwrites what other pages or instances saved since this
    /// copy was loaded, so the app writes through <see cref="Update"/> instead.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmp, path, overwrite: true);
        }
        catch { try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
    }

    /// <summary>How long <see cref="Update"/> waits for another process holding the settings lock before going on without it.</summary>
    public static TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(2);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> pathLocks = new(StringComparer.Ordinal);

    /// <summary>Atomic read-modify-write: under an in-process lock (per path) and an inter-process lock (flock on "settings.json.lock",
    /// released by the kernel if the holder dies), re-reads the current file, applies only <paramref name="change"/> and writes it back
    /// atomically (temp file + rename, mode 0600). Returns the saved state, so callers can refresh their copy. A corrupt file is kept as
    /// "settings.json.corrupt" before being replaced. If the lock is not obtained within <see cref="LockTimeout"/> it goes on without it
    /// (still re-read + atomic rename), so a stuck process never blocks the app.</summary>
    public static IlmenyxSettings Update(string path, Action<IlmenyxSettings> change) => UpdateAndGet(path, s => { change(s); return s; });

    /// <summary><see cref="Update"/> returning a value computed from the fresh state inside the lock (separate name so an assignment
    /// lambda like <c>s =&gt; s.X = v</c> always binds to <see cref="Update"/>).</summary>
    public static T UpdateAndGet<T>(string path, Func<IlmenyxSettings, T> change)
    {
        string full = Path.GetFullPath(path);
        lock (pathLocks.GetOrAdd(full, _ => new object()))
        {
            using var crossProcess = AcquireFileLock(full + ".lock", LockTimeout);
            var current = LoadCore(full, out bool corrupt, out var unreadable);
            if (unreadable is not null) throw new IOException("Settings file exists but cannot be read; not overwriting it: " + unreadable.Message, unreadable);
            if (corrupt) { try { File.Copy(full, full + ".corrupt", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
            T result = change(current);
            current.Save(full);
            return result;
        }
    }

    internal static FileStream? AcquireFileLock(string lockPath, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
                var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
                if (OperatingSystem.IsLinux()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                return new FileStream(lockPath, options); // .NET on Unix: FileShare.None = flock(LOCK_EX | LOCK_NB)
            }
            catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(15); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // timeout or read-only dir: go on unlocked
        }
    }

    public static string DefaultPath() => Path.Combine(IlmenyxPaths.ConfigFolder(), "settings.json");
}
