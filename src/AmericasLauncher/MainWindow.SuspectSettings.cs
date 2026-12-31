// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern WingVIn-style left-sidebar Game Settings dialog for Suspect (Classic &amp; Native).
/// Parses every documented setting directly from data\7952987A\settings.ini ([picture], [layer], [untested]),
/// merges built-in defaults if settings.ini is missing, and persists DLC &amp; SUSPECT_NATIVE_* env overrides.
/// </summary>
public partial class MainWindow
{
    private const string SuspectUltimateId = "9PN4LLBR8RCH";
    private const string SuspectViceCityId = "9PLVSSH8849X";

    private sealed record SuspectKeyPlacement(string TabId, string Group);

    private static readonly Dictionary<string, SuspectKeyPlacement> SuspectPlacements = new(StringComparer.OrdinalIgnoreCase)
    {
        // Display & Upscaling
        ["resolution"] = new("display", "Screen"),
        ["frame_rate"] = new("display", "Screen"),
        ["sync_interval"] = new("display", "Screen"),
        ["upscaler"] = new("display", "Upscaling"),
        ["upscaler_mode"] = new("display", "Upscaling"),
        ["upscaler_sharpening"] = new("display", "Upscaling"),
        ["frame_generation"] = new("display", "Frame generation"),
        ["frame_generator"] = new("display", "Frame generation"),
        ["reflex"] = new("display", "Latency"),
        ["frame_warp"] = new("display", "Latency"),
        ["frame_warp_reach"] = new("display", "Latency"),
        ["gamma"] = new("display", "Brightness & HUD"),
        ["exposure"] = new("display", "Brightness & HUD"),
        ["hud_placement"] = new("display", "Brightness & HUD"),
        ["hud_scale"] = new("display", "Brightness & HUD"),

        // World & Effects
        ["texture_detail"] = new("world", "Detail & World"),
        ["crowd_density"] = new("world", "Detail & World"),
        ["traffic_density"] = new("world", "Detail & World"),
        ["draw_distance"] = new("world", "Detail & World"),
        ["motion_blur"] = new("world", "Effects"),
        ["motion_blur_limit"] = new("world", "Effects"),
        ["motion_blur_scale"] = new("world", "Effects"),
        ["depth_of_field"] = new("world", "Effects"),
        ["vignette"] = new("world", "Effects"),
        ["aim_vignette"] = new("world", "Effects"),
        ["dark_edges"] = new("world", "Effects"),
        ["screen_overlay"] = new("world", "Effects"),
        ["lens_flare"] = new("world", "Effects"),
        ["heat_haze"] = new("world", "Effects"),

        // Game & DLC
        ["language"] = new("game", "General"),
        ["first_person"] = new("game", "Camera"),

        // Advanced & Layer
        ["nvapi_cvv"] = new("advanced", "Performance & Cache"),
        ["preload_workers"] = new("advanced", "Performance & Cache"),
        ["keep_graphics_pipelines"] = new("advanced", "Performance & Cache"),
        ["pipeline_cache_dir"] = new("advanced", "Performance & Cache"),
        ["scaling_mode"] = new("advanced", "Rendering"),
        ["taa"] = new("advanced", "Rendering"),
    };

    private static readonly string[] SuspectDisplayGroupOrder = ["Screen", "Upscaling", "Frame generation", "Latency", "Brightness & HUD"];
    private static readonly string[] SuspectWorldGroupOrder = ["Detail & World", "Effects"];
    private static readonly string[] SuspectControlsGroupOrder = ["PC Controls & Input"];
    private static readonly string[] SuspectGameGroupOrder = ["General", "Camera", "Owned content"];
    private static readonly string[] SuspectAdvancedGroupOrder = ["Performance & Cache", "Rendering", "Overrides", "Engine overrides"];

    // Built-in core defaults if settings.ini doesn't exist yet.
    private static readonly IniSettingsSchema.SettingEntry[] SuspectBuiltinEntries =
    [
        new("picture", "language", "Language", "In-game menu and overlay language.", ["default", "en", "de", "fr", "pl", "tr", "zh-CN", "zh-TW", "es", "pt-BR", "ru", "it", "cs"], "default", true),
        new("picture", "resolution", "Resolution", "Output resolution (applies on next start).", ["default", "3840x2160", "5120x1440", "3440x1440", "2560x1440", "1920x1080", "1664x936", "1280x720"], "default", true),
        new("picture", "frame_rate", "Frame-rate cap", "Target frame-rate limit.", ["default", "30", "40", "60", "120", "144", "240", "unlimited"], "default", true),
        new("picture", "sync_interval", "Sync interval", "Present interval (0 = unlocked, 1 = VSync).", ["default", "0", "1", "2"], "default", true),
        new("picture", "upscaler", "Upscaler", "Select DLSS, FSR, DittoSR, or off.", ["default", "off", "dlss", "fsr", "dittosr"], "default", true),
        new("picture", "upscaler_mode", "Upscaler mode", "Render resolution preset.", ["default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance"], "default", true),
        new("picture", "upscaler_sharpening", "Sharpening", "Upscaler sharpening strength.", ["default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1"], "default", true),
        new("picture", "frame_generation", "Frame generation", "Generated frame multiplier.", ["default", "off", "2x", "3x", "4x", "5x", "6x"], "default", true),
        new("picture", "frame_generator", "Frame generator", "DLSS, FSR, MVFG, or Ditto frame generation.", ["default", "dlss", "fsr", "mvfg", "ditto"], "default", true),
        new("picture", "reflex", "NVIDIA Reflex", "Low latency mode.", ["default", "off", "on", "boost"], "default", true),
        new("picture", "frame_warp", "NVIDIA Frame Warp", "Warps the 3D view to latest aim.", ["default", "off", "on"], "default", true),
        new("picture", "frame_warp_reach", "Frame Warp reach", "Maximum prediction reach for Frame Warp.", ["default", "low", "medium", "high"], "default", true),
        new("picture", "texture_detail", "Texture detail", "Streamed texture resolution.", ["default", "full", "1 level down", "2 levels down"], "default", true),
        new("picture", "crowd_density", "Crowd density", "Ambient pedestrian spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),
        new("picture", "traffic_density", "Traffic density", "Ambient vehicle spawn density.", ["default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%"], "default", true),
        new("picture", "draw_distance", "Draw distance", "Scales object draw distance.", ["default", "20%", "30%", "40%", "50%", "60%", "70%", "80%", "90%", "100%", "125%", "150%"], "default", true),
        new("picture", "hud_placement", "HUD placement", "Adjusts HUD screen bounds.", ["default", "normal", "narrow", "wide"], "default", true),
        new("picture", "hud_scale", "HUD scale", "Overall HUD scaling factor.", ["default", "75%", "100%", "125%", "150%"], "default", true),
        new("picture", "exposure", "Exposure", "Overall image exposure adjustment.", ["default", "-1.0", "-0.5", "0.0", "0.5", "1.0"], "default", true),
        new("picture", "gamma", "Gamma", "Overall image brightness curve.", ["default", "1.8", "2.0", "2.2", "2.4", "2.6"], "default", true),
        new("picture", "nvapi_cvv", "NVAPI CPU-Visible VRAM (CVV)", "Uses NVAPI CVV for faster uploads (applies on next start).", ["default", "off", "on"], "default", true),
        new("picture", "preload_workers", "Preload workers", "Worker threads used while preloading assets.", ["default", "2", "4", "6", "8", "12", "16"], "default", true),
        new("picture", "scaling_mode", "Scaling mode", "Display scaling method.", ["default", "bilinear", "bicubic", "nearest"], "default", true),
        new("picture", "taa", "TAA", "Temporal anti-aliasing.", ["default", "off", "on"], "default", true),
        new("picture", "first_person", "First-person view (F7)", "Character's view on foot and while driving.", ["default", "off", "on"], "default", true),
        new("picture", "motion_blur", "Motion blur", "Camera motion blur.", ["default", "off", "on"], "default", true),
        new("picture", "motion_blur_limit", "Motion blur limit", "Maximum blur sample distance.", ["default", "low", "medium", "high"], "default", true),
        new("picture", "motion_blur_scale", "Motion blur scale", "Intensity multiplier for motion blur.", ["default", "0.25", "0.5", "0.75", "1.0"], "default", true),
        new("picture", "vignette", "Vignette", "Darkened screen corners.", ["default", "off", "on"], "default", true),
        new("picture", "aim_vignette", "Aim vignette", "Dark vignette when aiming or speeding.", ["default", "off", "on"], "default", true),
        new("picture", "depth_of_field", "Depth of field", "Depth-of-field blur.", ["default", "off", "on"], "default", true),
        new("picture", "lens_flare", "Lens flare", "Camera lens flare effects.", ["default", "off", "on"], "default", true),
        new("picture", "heat_haze", "Heat haze", "Heat shimmer distortion.", ["default", "off", "on"], "default", true),
        new("picture", "dark_edges", "Dark edges", "Top, bottom, and side darkening.", ["default", "off", "on"], "default", true),
        new("picture", "screen_overlay", "Screen overlay", "In-game status overlay.", ["default", "off", "on"], "default", true),
        new("layer", "keep_graphics_pipelines", "Keep graphics pipelines", "Keep compiled graphics pipelines between starts.", ["default", "off", "on"], "default", true),
    ];

    private void SuspectGameSettings_Click(object sender, RoutedEventArgs e) => ShowSuspectGameSettings();

    /// <summary>Where Suspect Classic reads and writes its data. Launch Options win over the PC's variables, as they do when it starts.</summary>
    private string SuspectClassicDataDir()
    {
        var env = _launchStore.Get(RunnerIds.Suspect)?.Env;
        return SuspectPackage.ClassicDataDir(
            name => env?.TryGetValue(name, out var value) == true ? value : Environment.GetEnvironmentVariable(name),
            Path.GetDirectoryName(SuspectPackage.ExePathFor(false)) ?? SuspectPackage.ClassicDir,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    private string SuspectSettingsPath(bool native)
    {
        if (!native) return Path.Combine(SuspectClassicDataDir(), "7952987A", "settings.ini");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var alt = Path.Combine(local, "suspect-native", "data", "7952987A", "settings.ini");
        if (File.Exists(alt)) return alt;
        var primary = Path.Combine(SuspectPackage.DirFor(native), "data", "7952987A", "settings.ini");
        if (File.Exists(primary)) return primary;
        return alt;
    }

    private void ShowSuspectGameSettings()
    {
        var native = SuspectIsNative;
        var edition = native ? "Native" : "Classic";
        var path = SuspectSettingsPath(native);

        var parsed = IniSettingsSchema.ParseFile(path);
        var seenKeys = new HashSet<string>(parsed.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
        var merged = new List<IniSettingsSchema.SettingEntry>(parsed);
        foreach (var builtin in SuspectBuiltinEntries)
            if (seenKeys.Add(builtin.Key))
                merged.Add(builtin);

        var launchOpts = _launchStore.Get(RunnerIds.Suspect);
        var curEnv = launchOpts?.Env ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Env(string k, string fb = "default") => curEnv.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fb;

        var rawOwned = Env("SUSPECT_NATIVE_OWNED", Env("SUSPECT_OWNED", ""));
        var hasUltimate = rawOwned.Contains(SuspectUltimateId, StringComparison.OrdinalIgnoreCase);
        var hasViceCity = rawOwned.Contains(SuspectViceCityId, StringComparison.OrdinalIgnoreCase);

        // Launch env controls
        var dlcUltimateBox = new CheckBox { Content = "Enabled", IsChecked = hasUltimate, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };
        var dlcViceCityBox = new CheckBox { Content = "Enabled", IsChecked = hasViceCity, FontSize = 12.5, Foreground = ThemeBrushes.Get("Text.Body") };

        var pcControlsBox = BuildSettingsCombo(["default", "suspect", "off"], Env("SUSPECT_NATIVE_PC_CONTROLS"), "SUSPECT_NATIVE_PC_CONTROLS");
        var mnkBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_MNK"), "SUSPECT_NATIVE_MNK");
        var noPadsBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_NO_PADS"), "SUSPECT_NATIVE_NO_PADS");

        var mfgUnlockerBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_MFG_UNLOCKER"), "SUSPECT_NATIVE_MFG_UNLOCKER");
        var fgBackendBox = BuildSettingsCombo(["default", "streamline", "fsr", "xess", "mvfg"], Env("SUSPECT_NATIVE_FG_BACKEND"), "SUSPECT_NATIVE_FG_BACKEND");
        var scriptNullBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_SCRIPT_NULL"), "SUSPECT_NATIVE_SCRIPT_NULL");
        var dlcOwnedEnvBox = BuildSettingsCombo(["default", "0", "1"], Env("SUSPECT_NATIVE_DLC_OWNED"), "SUSPECT_NATIVE_DLC_OWNED");

        var displayItems = new List<(string Group, SettingsControlRow Row)>();
        var worldItems = new List<(string Group, SettingsControlRow Row)>();
        var controlsItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("PC Controls & Input", BuildIniSettingRow("PC controls mode (Native)", "SUSPECT_NATIVE_PC_CONTROLS — built-in keyboard/mouse handler.", pcControlsBox, "pc controls mnk keyboard mouse env", "PC Controls & Input")),
            ("PC Controls & Input", BuildIniSettingRow("Mouse & keyboard enabled (Native)", "SUSPECT_NATIVE_MNK — 1 enables, 0 disables.", mnkBox, "mnk keyboard mouse env", "PC Controls & Input")),
            ("PC Controls & Input", BuildIniSettingRow("Disable gamepads (Native)", "SUSPECT_NATIVE_NO_PADS — 1 ignores controllers.", noPadsBox, "pads controllers disable env", "PC Controls & Input")),
        };
        var gameItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Owned content", BuildIniSettingRow("DLC: Ultimate Edition", "Adds Ultimate Edition entitlement to SUSPECT_OWNED / SUSPECT_NATIVE_OWNED.", dlcUltimateBox, "dlc ultimate edition owned", "Owned content")),
            ("Owned content", BuildIniSettingRow("DLC: Vice City Pack", "Adds Vice City Pack entitlement to SUSPECT_OWNED / SUSPECT_NATIVE_OWNED.", dlcViceCityBox, "dlc vice city pack owned", "Owned content")),
        };
        var advancedItems = new List<(string Group, SettingsControlRow Row)>
        {
            ("Overrides", BuildIniSettingRow("MFG Unlocker (Native)", "SUSPECT_NATIVE_MFG_UNLOCKER — enable/disable MFG unlocker DLL.", mfgUnlockerBox, "mfg unlocker frame generation env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Frame gen backend (Native)", "SUSPECT_NATIVE_FG_BACKEND — streamline, fsr, xess, or mvfg.", fgBackendBox, "fg backend streamline fsr xess mvfg env", "Overrides")),
            ("Overrides", BuildIniSettingRow("Script null guard (Native)", "SUSPECT_NATIVE_SCRIPT_NULL — answer calls on missing script objects.", scriptNullBox, "script null crash guard env", "Overrides")),
            ("Overrides", BuildIniSettingRow("DLC owned flag (Native)", "SUSPECT_NATIVE_DLC_OWNED — force DLC entitlement flag.", dlcOwnedEnvBox, "dlc owned flag env", "Overrides")),
        };

        var controls = new List<(IniSettingsSchema.SettingEntry Entry, ComboBox Box)>();
        foreach (var entry in merged)
        {
            var current = entry.IsCommented ? "default" : entry.CurrentValue;
            var box = BuildSettingsCombo(entry.Choices, current, entry.Description);
            controls.Add((entry, box));

            string tabId;
            string group;
            if (SuspectPlacements.TryGetValue(entry.Key, out var placement))
            {
                tabId = placement.TabId;
                group = placement.Group;
            }
            else if (entry.Section.Equals("untested", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "advanced";
                group = "Engine overrides";
            }
            else if (entry.Section.Equals("layer", StringComparison.OrdinalIgnoreCase))
            {
                tabId = "advanced";
                group = "Performance & Cache";
            }
            else
            {
                tabId = "world";
                group = "Detail & World";
            }

            var row = BuildIniSettingRow(entry.Label, entry.Description, box, $"{entry.Key} {entry.Section}", group);
            switch (tabId)
            {
                case "display": displayItems.Add((group, row)); break;
                case "world": worldItems.Add((group, row)); break;
                case "game": gameItems.Add((group, row)); break;
                default: advancedItems.Add((group, row)); break;
            }
        }

        var sections = new List<SettingsSectionTab>
        {
            new("display", "Display & Upscaling", "Resolution, frame-rate cap, upscaler, frame generation, latency, and HUD.", "\uE7F4", SortByGroupOrder(displayItems, SuspectDisplayGroupOrder)),
            new("world", "World & Effects", "Texture detail, draw distance, density, and post-processing effects.", "\uE706", SortByGroupOrder(worldItems, SuspectWorldGroupOrder)),
            new("controls", "Controls", "PC keyboard, mouse, and controller overrides for Suspect Native.", "\uE7FC", SortByGroupOrder(controlsItems, SuspectControlsGroupOrder)),
            new("game", "Game & DLC", "Language, first-person view, and owned DLC entitlements.", "\uE74C", SortByGroupOrder(gameItems, SuspectGameGroupOrder)),
            new("advanced", "Advanced", "CVV, pipeline cache, scaling, SUSPECT_NATIVE_* overrides, and all [untested] engine overrides.", "\uE90F", SortByGroupOrder(advancedItems, SuspectAdvancedGroupOrder)),
        };

        var note = $"Showing {merged.Count} settings.ini option(s) ({parsed.Count} from file) + DLC & SUSPECT_NATIVE_* env options. Resolution and CVV apply on next start. You can change other settings in-game by pressing F10.";

        Window? dialogRef = null;
        var win = ShowSidebarSettingsDialog(
            $"Suspect {edition} — Game Settings",
            path,
            note,
            sections,
            onSave: status =>
            {
                try
                {
                    var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var keySections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (entry, box) in controls)
                    {
                        var chosen = SelectedComboTag(box);
                        var initial = entry.IsCommented ? "default" : entry.CurrentValue;
                        if (!string.Equals(chosen, initial, StringComparison.OrdinalIgnoreCase))
                        {
                            updates[entry.Key] = chosen;
                            keySections[entry.Key] = string.IsNullOrWhiteSpace(entry.Section) ? "picture" : entry.Section;
                        }
                    }
                    if (updates.Count > 0)
                        IniSettingsSchema.WriteUpdates(path, updates, keySections);

                    var options = _launchStore.Get(RunnerIds.Suspect);
                    var env = new Dictionary<string, string>(options?.Env ?? new(), StringComparer.OrdinalIgnoreCase);
                    var ids = new List<string>();
                    if (dlcUltimateBox.IsChecked == true) ids.Add(SuspectUltimateId);
                    if (dlcViceCityBox.IsChecked == true) ids.Add(SuspectViceCityId);
                    if (ids.Count > 0)
                    {
                        var joined = string.Join(",", ids);
                        env["SUSPECT_OWNED"] = joined;
                        env["SUSPECT_NATIVE_OWNED"] = joined;
                    }
                    else
                    {
                        env.Remove("SUSPECT_OWNED");
                        env.Remove("SUSPECT_NATIVE_OWNED");
                    }

                    SetEnvOrRemove(env, "SUSPECT_NATIVE_PC_CONTROLS", SelectedComboTag(pcControlsBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_MNK", SelectedComboTag(mnkBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_NO_PADS", SelectedComboTag(noPadsBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_MFG_UNLOCKER", SelectedComboTag(mfgUnlockerBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_FG_BACKEND", SelectedComboTag(fgBackendBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_SCRIPT_NULL", SelectedComboTag(scriptNullBox));
                    SetEnvOrRemove(env, "SUSPECT_NATIVE_DLC_OWNED", SelectedComboTag(dlcOwnedEnvBox));

                    _launchStore.Set(RunnerIds.Suspect, new RunnerLaunchOptions { Env = env, ExtraArgs = options?.ExtraArgs ?? "" });
                    var launchErr = _launchStore.Save();

                    SuspectLog($"Saved Suspect {edition} game settings ({updates.Count} INI change(s) + env options).");
                    status.Text = launchErr == null
                        ? $"Saved {updates.Count} setting(s), DLC, and env options to {path}."
                        : $"Saved settings.ini, but env options could not be saved: {launchErr}";
                    status.Foreground = ThemeBrushes.Get(launchErr == null ? "Status.Success" : "Status.Attention");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    status.Text = "Could not save: " + ex.Message;
                    status.Foreground = ThemeBrushes.Get("Status.DangerMuted");
                }
            },
            onOpenFile: status =>
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        status.Text = "settings.ini does not exist yet. Start Suspect once first.";
                        return;
                    }
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                }
                catch (Exception ex) { status.Text = "Could not open file: " + ex.Message; }
            },
            extraLeftButton: ("Nvidia Shader Heap", async () =>
            {
                Opened("suspect:nvheap");
                if (_runnerRegistry.FindProfile(RunnerIds.Suspect) is not { } sp)
                    return "Suspect runner profile not found.";
                return await ApplyVodkaProfileAsync(dialogRef ?? this, sp);
            }));

        dialogRef = win;
        win.ShowDialog();
    }
}
