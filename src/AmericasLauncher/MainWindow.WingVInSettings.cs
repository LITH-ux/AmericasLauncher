// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern tabbed Game Settings dialog for WingVIn (%LOCALAPPDATA%\wingvin\config.toml).
/// Organizes display, graphics, DLSS 5 / neural rendering, quality-of-life, advanced graphics, and system settings.
/// Uses ComboBoxItem directly so labels always render properly under ModernComboBox templates.
/// </summary>
public partial class MainWindow
{
    private void WingVInGameSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!WingVInService.IsInstalled)
        {
            LocBox.Show("Install WingVIn first.", "WingVIn — Game Settings", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ResolveWingVInGameFolder() is { } gameFolder)
        {
            try { WingVInService.WriteGameDir(gameFolder); } catch { }
        }

        var values = WingVInService.ReadConfig();
        string GetStr(string sec, string key, string fallback) =>
            values.TryGetValue((sec, key), out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;
        bool GetBool(string sec, string key, bool fallback) =>
            values.TryGetValue((sec, key), out var v)
                ? (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1")
                : fallback;
        double GetDouble(string sec, string key, double fallback) =>
            values.TryGetValue((sec, key), out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d
                : fallback;

        var pending = new List<Func<(string Section, string Key, string RawTomlValue)>>();
        var setters = new Dictionary<(string Section, string Key), Action<string>>();

        UIElement SettingsRow(string label, FrameworkElement control, string? tip)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Body"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0),
                TextWrapping = TextWrapping.Wrap,
                ToolTip = tip
            };
            Grid.SetColumn(control, 1);
            grid.Children.Add(tb);
            grid.Children.Add(control);
            return grid;
        }

        ComboBox BuildCombo((string Value, string Label)[] items, string current, string fallback, string? tip, double width = 230)
        {
            var box = new ComboBox
            {
                Width = width,
                Height = 32,
                ToolTip = tip
            };
            var list = items.ToList();
            if (!list.Any(i => string.Equals(i.Value, current, StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(current))
                list.Insert(0, (current, current));

            ComboBoxItem? selected = null;
            foreach (var (val, lbl) in list)
            {
                var item = new ComboBoxItem { Content = lbl, Tag = val };
                box.Items.Add(item);
                if (selected == null && string.Equals(val, current, StringComparison.OrdinalIgnoreCase))
                    selected = item;
            }
            box.SelectedItem = selected ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault(i =>
                string.Equals(i.Tag as string, fallback, StringComparison.OrdinalIgnoreCase))
                ?? (box.Items.Count > 0 ? box.Items[0] : null);
            return box;
        }

        string SelectedTag(ComboBox box, string fallback) =>
            (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

        UIElement MakeComboRow(string label, string sec, string key, (string Value, string Label)[] items, string fallback, string? tip = null)
        {
            var box = BuildCombo(items, GetStr(sec, key, fallback), fallback, tip);
            pending.Add(() => (sec, key, $"\"{SelectedTag(box, fallback)}\""));
            setters[(sec, key)] = v =>
            {
                var hit = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, v, StringComparison.OrdinalIgnoreCase));
                if (hit != null) box.SelectedItem = hit;
            };
            return SettingsRow(label, box, tip);
        }

        UIElement MakeRawComboRow(string label, string sec, string key, (string Value, string Label)[] items, string fallback, string? tip = null)
        {
            var box = BuildCombo(items, GetStr(sec, key, fallback), fallback, tip);
            pending.Add(() => (sec, key, SelectedTag(box, fallback)));
            setters[(sec, key)] = v =>
            {
                var hit = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, v, StringComparison.OrdinalIgnoreCase));
                if (hit != null) box.SelectedItem = hit;
            };
            return SettingsRow(label, box, tip);
        }

        UIElement MakeComboRowRawWrite(string label, string sec, string key, (string Value, string Label)[] items, string fallback, string? tip = null)
        {
            var box = BuildCombo(items, GetStr(sec, key, fallback), fallback, tip);
            pending.Add(() =>
            {
                var v = SelectedTag(box, fallback);
                return (sec, key, v is "true" or "false" ? v : $"\"{v}\"");
            });
            setters[(sec, key)] = v =>
            {
                var hit = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, v, StringComparison.OrdinalIgnoreCase));
                if (hit != null) box.SelectedItem = hit;
            };
            return SettingsRow(label, box, tip);
        }

        UIElement MakeCheckRow(string label, string sec, string key, bool fallback, string? tip = null)
        {
            var cb = new CheckBox
            {
                Content = label,
                IsChecked = GetBool(sec, key, fallback),
                Foreground = ThemeBrushes.Get("Text.Primary"),
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10),
                ToolTip = tip
            };
            pending.Add(() => (sec, key, cb.IsChecked == true ? "true" : "false"));
            setters[(sec, key)] = v => cb.IsChecked = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";
            return cb;
        }

        UIElement MakeSliderRow(string label, string sec, string key, double min, double max, double step, double fallback, string? tip = null)
        {
            var val = Math.Clamp(GetDouble(sec, key, fallback), min, max);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = step,
                IsSnapToTickEnabled = true,
                Value = val,
                Width = 175,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = tip
            };
            var readout = new TextBlock
            {
                Text = val.ToString("0.00", CultureInfo.InvariantCulture),
                Width = 44,
                TextAlignment = TextAlignment.Right,
                FontSize = 12.5,
                Foreground = ThemeBrushes.Get("Text.Body"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            slider.ValueChanged += (_, _) => readout.Text = slider.Value.ToString("0.00", CultureInfo.InvariantCulture);
            panel.Children.Add(slider);
            panel.Children.Add(readout);
            pending.Add(() => (sec, key, slider.Value.ToString("0.00", CultureInfo.InvariantCulture)));
            return SettingsRow(label, panel, tip);
        }

        Border MakeCard(string title, string subtitle, IEnumerable<UIElement> children)
        {
            var stack = new StackPanel();
            var heading = Txt(title, 14, "Text.Heading");
            heading.FontWeight = FontWeights.SemiBold;
            stack.Children.Add(heading);
            var sub = Txt(subtitle, 12, "Text.Muted");
            sub.Margin = new Thickness(0, 2, 0, 12);
            sub.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(sub);
            foreach (var c in children) stack.Children.Add(c);
            return new Border
            {
                Background = ThemeBrushes.Get("Surface.Inset"),
                BorderBrush = ThemeBrushes.Get("Border.Divider"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 14, 18, 10),
                Margin = new Thickness(0, 0, 12, 12),
                Child = stack
            };
        }

        Grid TwoColumn(UIElement left, UIElement right)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        // ── Tab 1: Display ──
        var displayTab = TwoColumn(
            MakeCard("Screen & Window", "Resolution, fullscreen mode, aspect ratio, HDR and cutscenes.",
            [
                MakeComboRow("Output resolution", "display", "output",
                [
                    ("monitor", "Match Monitor"),
                    ("1280x720", "1280 × 720 (HD)"),
                    ("1600x900", "1600 × 900"),
                    ("1920x1080", "1920 × 1080 (FHD)"),
                    ("1920x1200", "1920 × 1200"),
                    ("2560x1080", "2560 × 1080 (Ultrawide)"),
                    ("2560x1440", "2560 × 1440 (QHD)"),
                    ("2560x1600", "2560 × 1600"),
                    ("3440x1440", "3440 × 1440 (Ultrawide)"),
                    ("3840x1080", "3840 × 1080 (Super UW)"),
                    ("3840x1600", "3840 × 1600"),
                    ("3840x2160", "3840 × 2160 (4K UHD)"),
                    ("5120x1440", "5120 × 1440 (Dual QHD)"),
                    ("5120x2160", "5120 × 2160 (5K2K)")
                ], "monitor", "Choose the output resolution or Match Monitor."),
                MakeComboRow("Aspect ratio", "display", "aspect_ratio",
                [
                    ("auto", "Match Monitor"), ("16:9", "16:9"), ("16:10", "16:10"),
                    ("21:9", "21:9"), ("32:9", "32:9")
                ], "auto"),
                MakeComboRow("Cutscenes framing", "display", "cutscenes",
                [
                    ("full_width", "Full Width"), ("original", "Original"), ("fill", "Fill Screen")
                ], "full_width"),
                MakeComboRow("HUD placement", "display", "hud_placement",
                [
                    ("edges", "Screen Edges"), ("centered", "Centered")
                ], "edges"),
                MakeCheckRow("Fullscreen (borderless)", "display", "fullscreen", true),
                MakeCheckRow("VSync", "display", "vsync", false, "Stops tearing; adds some input lag."),
                MakeCheckRow("HDR10 output", "display", "hdr", false, "Requires Windows HDR enabled on your display."),
            ]),
            MakeCard("Pacing, AA & Overlay", "Frame pacing, Anti-Lag 2, menu FPS cap and performance HUD.",
            [
                MakeComboRow("Frame start", "display", "frame_start",
                [
                    ("anti_lag", "AMD Anti-Lag 2"), ("present_timed", "Present Timed"), ("off", "Off")
                ], "anti_lag"),
                MakeRawComboRow("Frame latency", "display", "frame_latency",
                [
                    ("1", "1 (Lowest latency)"), ("2", "2 (Smoother pipelining)")
                ], "1"),
                MakeComboRow("Menu frame rate cap", "display", "menu_frame_rate",
                [
                    ("off", "Off (Unlimited)"), ("60", "60 FPS"), ("30", "30 FPS")
                ], "off"),
                MakeComboRow("Anti-aliasing", "display", "anti_aliasing",
                [
                    ("taa2", "TAA 2"), ("taa", "TAA"), ("off", "Off")
                ], "taa2"),
                MakeComboRow("Performance HUD (F3)", "display", "perf_hud",
                [
                    ("off", "Off"), ("mini", "Mini"), ("fps", "FPS"), ("frame", "Frame"), ("full", "Full"), ("ultra", "Ultra")
                ], "off"),
                MakeComboRow("HUD corner", "display", "perf_hud_corner",
                [
                    ("top_left", "Top Left"), ("top_middle", "Top Middle"), ("top_right", "Top Right"),
                    ("bottom_left", "Bottom Left"), ("bottom_middle", "Bottom Middle"), ("bottom_right", "Bottom Right")
                ], "top_left"),
                MakeCheckRow("Frame Warp", "display", "frame_warp", false),
                MakeCheckRow("Show WingVIn overlay HUD", "display", "hud", false),
                MakeSliderRow("HUD scale", "display", "perf_hud_scale", 0.5, 2.0, 0.05, 1.0),
                MakeSliderRow("HUD background opacity", "display", "perf_hud_background", 0.0, 1.0, 0.05, 1.0),
            ])
        );

        // ── Tab 2: Graphics ──
        var graphicsTab = TwoColumn(
            MakeCard("Upscaling & Frame Generation", "FSR 4 / FSR 3, XeFG, DLSS frame gen and texture detail.",
            [
                MakeComboRow("Upscaler", "display", "upscaler",
                [
                    ("title", "Title Default"), ("fsr4", "AMD FSR 4"), ("fsr3", "AMD FSR 3"), ("off", "Off")
                ], "title"),
                MakeComboRow("Upscaler quality", "display", "upscaler_quality",
                [
                    ("native", "Native AA"), ("ultra_quality", "Ultra Quality"), ("quality", "Quality"),
                    ("balanced", "Balanced"), ("performance", "Performance"), ("ultra_performance", "Ultra Performance")
                ], "quality"),
                MakeComboRow("Frame generation", "display", "frame_generation",
                [
                    ("off", "Off"), ("fsr", "AMD FSR"), ("xefg", "Intel XeFG"),
                    ("lite", "DLSS Lite"), ("full", "DLSS Full")
                ], "off"),
                MakeRawComboRow("MFG lean", "display", "mfg_lean",
                [
                    ("1", "1 (By time)"), ("2", "2 (Default)"), ("3", "3"),
                    ("4", "4"), ("6", "6"), ("12", "12 (Nearest)")
                ], "2", "Higher leans generated frames harder toward the nearer rendered frame."),
                MakeComboRow("Texture detail", "display", "texture_detail",
                [
                    ("full", "100% (Full)"), ("half", "50% (Half)"), ("quarter", "25% (Quarter)")
                ], "full"),
                MakeCheckRow("Frame generation guard", "display", "frame_generation_guard", false),
                MakeCheckRow("FSR paced presentation", "display", "fsr_paced", false),
                MakeCheckRow("FSR graphics queue present", "display", "fsr_graphics_present", false),
            ]),
            MakeCard("Ray Tracing & Reflections", "Ray-traced lighting, shadows, reflections and regeneration.",
            [
                MakeComboRow("Ray tracing", "display", "ray_tracing",
                [
                    ("on", "On"), ("off", "Minimal (experimental)"), ("custom", "Custom")
                ], "on"),
                MakeComboRow("Ray tracing quality", "display", "ray_tracing_quality",
                [
                    ("console", "Console"), ("high", "High"), ("ultra", "Ultra")
                ], "console"),
                MakeComboRow("Ray regeneration quality", "display", "regeneration_quality",
                [
                    ("native", "Native AA"), ("ultra_quality", "Ultra Quality"), ("quality", "Quality"),
                    ("balanced", "Balanced"), ("performance", "Performance"), ("ultra_performance", "Ultra Performance")
                ], "performance"),
                MakeCheckRow("Ray-traced reflections", "display", "ray_traced_reflections", true),
                MakeCheckRow("Ray-traced lighting", "display", "ray_traced_lighting", true),
                MakeCheckRow("Ray-traced shadows", "display", "ray_traced_shadows", true),
                MakeCheckRow("Sharp sun shadows", "display", "sharp_sun_shadows", false),
                MakeCheckRow("Full reflections", "display", "full_reflections", false),
                MakeCheckRow("Ray regeneration", "display", "ray_regeneration", false),
                MakeCheckRow("Planar car mirrors", "display", "planar_car_mirrors", false),
                MakeCheckRow("Radiance cache", "display", "radiance_cache", false),
                MakeCheckRow("Smoother hair (FSR 4)", "display", "smoother_hair", false),
                MakeCheckRow("Clean detail changes", "display", "clean_detail_changes", false),
                MakeCheckRow("Enhanced car paint", "display", "car_paint", false),
                MakeSliderRow("Car paint strength", "display", "car_paint_strength", 0.0, 1.0, 0.05, 0.5),
            ])
        );

        // ── Tab 3: DLSS 5 & Neural Rendering ──
        var neuralTab = TwoColumn(
            MakeCard("DLSS 5 Neural Rendering (DLSSNR-AMD)", "Requires RDNA 3 or 4 and downloaded DLSSNR files.",
            [
                MakeCheckRow("Enable Neural Rendering", "display", "neural_rendering", false, "Turns on DLSSNR-AMD on RDNA 3/4 GPUs."),
                MakeComboRow("Neural model", "display", "neural_model",
                [
                    ("small_fp8", "Small FP8"),
                    ("small_fp8_optimized", "Small FP8 Optimized"),
                    ("silver_aardwold", "Silver Aardwold"),
                    ("silver_aardwold_optimized", "Silver Aardwold Optimized")
                ], "small_fp8"),
                MakeComboRow("Neural layers", "display", "neural_layers",
                [
                    ("quality", "Quality"), ("balanced", "Balanced"),
                    ("performance", "Performance"), ("ultra_performance", "Ultra Performance")
                ], "quality"),
                MakeComboRow("Neural style", "display", "neural_style",
                [
                    ("standard", "Standard"), ("natural", "Natural"), ("cinematic", "Cinematic")
                ], "standard"),
                MakeCheckRow("Style grade", "display", "neural_style_grade", true),
                MakeCheckRow("Grade acceleration", "display", "neural_grade_acceleration", true),
                MakeCheckRow("Automatic mask", "display", "neural_automatic_mask", true),
                MakeCheckRow("Skin linked to structure", "display", "neural_skin_linked", true),
                MakeCheckRow("Fixed seed", "display", "neural_seed_fixed", false),
                MakeCheckRow("Use pre-history", "display", "neural_pre_history", true),
                MakeCheckRow("FP16 history buffer", "display", "neural_history_f16", true),
            ]),
            MakeCard("Neural Strength & Blending", "Fine-tune intensity, tone, local structure, skin and history weight.",
            [
                MakeSliderRow("Intensity", "display", "neural_intensity", 0.0, 2.0, 0.05, 1.0),
                MakeSliderRow("Local tone", "display", "neural_local_tone", 0.0, 2.0, 0.05, 1.0),
                MakeSliderRow("Local structure", "display", "neural_local_structure", 0.0, 2.0, 0.05, 1.0),
                MakeSliderRow("Skin structure", "display", "neural_skin_structure", 0.0, 2.0, 0.05, 1.0),
                MakeSliderRow("History strength", "display", "neural_history_strength", 0.0, 1.0, 0.05, 1.0),
                MakeSliderRow("FSR sharpness", "display", "fsr_sharpness", 0.0, 1.0, 0.05, 0.0),
            ])
        );

        // ── Tab 4: Quality of Life ──
        var qolTab = TwoColumn(
            MakeCard("Startup & Gameplay", "Skip intros, fast boot options and gameplay conveniences.",
            [
                MakeComboRow("Skip videos", "title", "skip_bink",
                [
                    ("intro", "Intro only"), ("off", "Off"), ("not_looping", "Non-looping"), ("all", "All videos")
                ], "intro"),
                MakeCheckRow("Skip Press Play (load newest save)", "title", "skip_press_play", true),
                MakeCheckRow("Show WingVIn splash screen", "title", "splash", true),
                MakeCheckRow("WingVIn page in pause menu", "title", "menu", true),
                MakeCheckRow("Achievement popups", "title", "achievement_popups", true),
                MakeCheckRow("Enable add-ons / DLC entitlement", "title", "add_ons", true, "Reports store add-ons as owned."),
            ]),
            MakeCard("World & Extras", "Optional enhancements and Discord Rich Presence.",
            [
                MakeCheckRow("First-person mode", "title", "first_person", true),
                MakeCheckRow("Free-roam rain", "title", "free_roam_rain", false),
                MakeCheckRow("Phone extras", "title", "phone_extras", false),
                MakeCheckRow("Phone navigation keys", "display", "phone_navigation", false),
                MakeCheckRow("Fast simulation", "title", "fast_simulation", false),
                MakeCheckRow("Discord Rich Presence", "discord", "status", false),
                MakeCheckRow("Discord: show mission", "discord", "mission", true),
                MakeCheckRow("Discord: show location", "discord", "location", true),
                MakeCheckRow("Discord: show elapsed time", "discord", "elapsed", true),
            ])
        );

        // ── Tab 5: Advanced Graphics ──
        var advTab = TwoColumn(
            MakeCard("Post-Processing & Atmosphere", "Camera effects, clouds, fog, rain and colour grading.",
            [
                MakeCheckRow("Vignette & colour gradient", "display", "vignette", true),
                MakeCheckRow("Depth of field", "display", "depth_of_field", true),
                MakeCheckRow("Heat haze", "display", "heat_haze", true),
                MakeCheckRow("Clearer rain", "display", "clearer_rain", false),
                MakeCheckRow("Softer highlights", "display", "softer_highlights", false),
                MakeCheckRow("Detailed clouds", "display", "detailed_clouds", false),
                MakeCheckRow("Remove warm colour filter", "display", "colour_filter", false),
                MakeCheckRow("Cleaner uncovered ground", "display", "cleaner_uncovered_ground", false),
                MakeComboRow("Fog smoothing", "display", "fog_smoothing",
                [
                    ("filter", "Filter (Default)"), ("full", "Full"), ("off", "Off")
                ], "filter"),
            ]),
            MakeCard("Shaders, Water & Detail", "Fine-grained rendering quality and shader replacements.",
            [
                MakeComboRowRawWrite("Fast shaders", "display", "fast_shaders",
                [
                    ("auto", "Auto"), ("true", "On (All compatible)"), ("false", "Off")
                ], "auto"),
                MakeComboRow("Small objects culling", "display", "small_objects",
                [
                    ("default", "Default"), ("fewer", "Fewer"), ("fewest", "Fewest")
                ], "default"),
                MakeCheckRow("Water reflection filter", "display", "water_filter", true),
                MakeCheckRow("Stronger water reflections", "display", "stronger_water_reflections", false),
                MakeCheckRow("Realistic window glass", "display", "window_glass", false),
                MakeSliderRow("Window glass strength", "display", "window_glass_strength", 0.05, 1.0, 0.05, 0.5),
                MakeSliderRow("Window glass distance (m)", "display", "window_glass_distance", 0.0, 50.0, 1.0, 6.0),
                MakeCheckRow("Smooth reflection shadows", "display", "smooth_reflection_shadows", false),
                MakeCheckRow("Sharp reflection shadows", "display", "sharp_reflection_shadows", false),
                MakeCheckRow("Small light occlusion", "dev", "small_light_occlusion", false),
                MakeCheckRow("Fast BC pack compression", "dev", "fast_bcpack", true),
                MakeCheckRow("Compute lanes optimization", "dev", "compute_lanes", true),
                MakeCheckRow("Use RT cores", "dev", "rt_cores", true),
                MakeCheckRow("Recoded shaders", "dev", "recoded_shaders", true),
            ])
        );

        // ── Tab 6: General & System ──
        var generalTab = TwoColumn(
            MakeCard("Console, Shaders & GPU", "Console target, shader precompilation and AMD options.",
            [
                MakeComboRow("Console profile", "title", "console",
                [
                    ("series-x", "Xbox Series X"), ("series-s", "Xbox Series S (lower VRAM)")
                ], "series-x"),
                MakeComboRow("Precompile shaders", "run", "precompile",
                [
                    ("all", "All shaders"), ("smart", "Essential shaders first"), ("first", "Previously used"), ("off", "Off")
                ], "all"),
                MakeCheckRow("Load cached shader objects at startup", "run", "warm_objects", true),
                MakeCheckRow("Keep invalid shader cache", "run", "keep_invalid_cache", false),
                MakeCheckRow("Memory compression (Radeon RX 9000)", "driver", "memory_compression", true),
                MakeCheckRow("Refresh slots (frame gen)", "display", "refresh_slots", true),
                MakeCheckRow("XeFG async compute", "display", "xefg_async", true),
                MakeCheckRow("Frame catch-up", "display", "frame_catch_up", true),
                MakeCheckRow("Adaptive stock shaders", "run", "adaptive_stock", true),
                MakeCheckRow("Keep performance history", "run", "performance_history", false),
            ]),
            MakeCard("Audio & Input", "Sound output, keyboard/mouse and controller support.",
            [
                MakeComboRow("Controller icons", "input", "controller_icons",
                [
                    ("auto", "Auto"), ("xbox", "Xbox"), ("playstation", "PlayStation"),
                    ("nintendo", "Nintendo Switch"), ("steam", "Steam Controller")
                ], "auto"),
                MakeCheckRow("Mute audio", "audio", "mute", false),
                MakeCheckRow("DualSense speaker", "audio", "controller_speaker", true),
                MakeCheckRow("Keyboard & mouse enabled", "input", "keyboard_mouse", true),
                MakeCheckRow("Mouse invert Y", "input", "mouse_invert_y", false),
                MakeCheckRow("Keep mouse in window", "input", "mouse_in_window", true),
                MakeCheckRow("Keyboard input for mods", "input", "keyboard_to_title", false),
                MakeCheckRow("Mouse capture for mods", "input", "mouse_capture", false),
                MakeCheckRow("Steam Controller HD haptics", "input", "steam_haptics", true),
                MakeCheckRow("Adaptive triggers (DualSense)", "input", "adaptive_triggers", true),
                MakeCheckRow("Walk & drive in phone apps", "input", "phone_walk", true),
                MakeCheckRow("Vehicle camera auto-center", "input", "vehicle_camera_centers", true),
                MakeCheckRow("Drive with left stick", "input", "drive_with_stick", false),
                MakeCheckRow("Allow gamepad in background", "input", "background_gamepad", false),
                MakeCheckRow("Nintendo button layout by label", "input", "nintendo_by_label", true),
            ])
        );

        var pages = new (string Label, UIElement Content)[]
        {
            ("Display", displayTab),
            ("Graphics", graphicsTab),
            ("DLSS 5 & Neural", neuralTab),
            ("Quality of Life", qolTab),
            ("Advanced Graphics", advTab),
            ("General & System", generalTab),
        };

        var tabBar = new WrapPanel { Margin = new Thickness(0, 12, 0, 14) };
        var contentHost = new ContentControl();
        var tabButtons = new List<ToggleButton>();

        void SelectTab(int index)
        {
            for (var i = 0; i < tabButtons.Count; i++)
            {
                var active = i == index;
                tabButtons[i].IsChecked = active;
                tabButtons[i].Background = ThemeBrushes.Get(active ? "Accent.Red" : "Surface.Input");
                tabButtons[i].Foreground = ThemeBrushes.Get(active ? "Text.OnAccent" : "Text.Body");
            }
            contentHost.Content = pages[index].Content;
        }

        for (var i = 0; i < pages.Length; i++)
        {
            var idx = i;
            var btn = new ToggleButton
            {
                Content = pages[i].Label,
                Padding = new Thickness(15, 7, 15, 7),
                Margin = new Thickness(0, 0, 8, 6),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) => SelectTab(idx);
            tabButtons.Add(btn);
            tabBar.Children.Add(btn);
        }
        SelectTab(0);

        var win = NewDialog("WingVIn — Game Settings", 1040, 760);
        win.MinWidth = 860;
        win.MinHeight = 560;
        win.ResizeMode = ResizeMode.CanResize;

        var statusText = Txt("Changes apply on the next launch. You can also adjust settings in-game from the WingVIn pause menu page.", 12, "Text.Muted");
        statusText.Margin = new Thickness(0, 8, 0, 0);

        var openBtn = new Button
        {
            Content = "Open config.toml",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0)
        };
        openBtn.Click += (_, _) => OpenWingVInConfig();

        var saveBtn = new Button
        {
            Content = "Save",
            Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(20, 7, 20, 7),
            Margin = new Thickness(0, 0, 8, 0),
            IsDefault = true
        };
        saveBtn.Click += (_, _) =>
        {
            try
            {
                var updates = pending.Select(p => p()).ToList();
                WingVInService.WriteConfig(updates);
                statusText.Text = "Saved to config.toml. You can also adjust settings in-game from the WingVIn pause menu page.";
                statusText.Foreground = ThemeBrushes.Get("Status.Success");
            }
            catch (Exception ex)
            {
                statusText.Text = "Failed to save config.toml: " + ex.Message;
                statusText.Foreground = ThemeBrushes.Get("Status.DangerMuted");
            }
        };

        var closeBtn = new Button
        {
            Content = "Close",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(16, 7, 16, 7),
            IsCancel = true
        };

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var leftFooter = new StackPanel { Orientation = Orientation.Horizontal };
        leftFooter.Children.Add(openBtn);
        DockPanel.SetDock(leftFooter, Dock.Left);
        var rightFooter = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        rightFooter.Children.Add(saveBtn);
        rightFooter.Children.Add(closeBtn);
        DockPanel.SetDock(rightFooter, Dock.Right);
        footer.Children.Add(leftFooter);
        footer.Children.Add(rightFooter);

        var header = new StackPanel();
        var titleText = Txt("WingVIn — Game Settings", 20, "Text.Heading");
        titleText.FontWeight = FontWeights.Bold;
        header.Children.Add(titleText);
        var pathText = Txt(WingVInService.ConfigPath, 11.5, "Text.Muted");
        pathText.Margin = new Thickness(0, 2, 0, 0);
        header.Children.Add(pathText);

        void ApplyPreset(string name, (string Sec, string Key, string Value)[] entries, string? note = null)
        {
            foreach (var (sec, key, val) in entries)
                if (setters.TryGetValue((sec, key), out var set)) set(val);
            statusText.Text = note ?? $"Applied {name} preset (experimental). Click Save to write to config.toml.";
            statusText.Foreground = ThemeBrushes.Get("Accent.Gold");
        }

        (string Sec, string Key, string Value)[] PresetQuality() =>
        [
            ("title", "console", "series-x"),
            ("display", "upscaler", "fsr4"),
            ("display", "upscaler_quality", "quality"),
            ("display", "texture_detail", "full"),
            ("display", "ray_tracing", "on"),
            ("display", "ray_tracing_quality", "ultra"),
            ("display", "ray_traced_reflections", "true"),
            ("display", "ray_traced_lighting", "true"),
            ("display", "ray_traced_shadows", "true"),
            ("display", "small_objects", "default"),
            ("display", "fog_smoothing", "full"),
            ("display", "frame_start", "anti_lag"),
            ("display", "depth_of_field", "true"),
        ];

        (string Sec, string Key, string Value)[] PresetBalanced() =>
        [
            ("title", "console", "series-x"),
            ("display", "upscaler", "fsr4"),
            ("display", "upscaler_quality", "balanced"),
            ("display", "texture_detail", "full"),
            ("display", "ray_tracing", "on"),
            ("display", "ray_tracing_quality", "console"),
            ("display", "ray_traced_reflections", "true"),
            ("display", "ray_traced_lighting", "true"),
            ("display", "ray_traced_shadows", "true"),
            ("display", "small_objects", "default"),
            ("display", "fog_smoothing", "filter"),
            ("display", "frame_start", "anti_lag"),
            ("display", "depth_of_field", "true"),
        ];

        (string Sec, string Key, string Value)[] PresetPerformance() =>
        [
            ("title", "console", "series-x"),
            ("display", "upscaler", "fsr4"),
            ("display", "upscaler_quality", "performance"),
            ("display", "texture_detail", "full"),
            ("display", "ray_tracing", "off"),
            ("display", "ray_traced_reflections", "false"),
            ("display", "ray_traced_lighting", "false"),
            ("display", "ray_traced_shadows", "false"),
            ("display", "small_objects", "fewer"),
            ("display", "fog_smoothing", "filter"),
            ("display", "frame_start", "anti_lag"),
            ("display", "depth_of_field", "false"),
        ];

        (string Sec, string Key, string Value)[] PresetLowVram() =>
        [
            ("title", "console", "series-s"),
            ("display", "upscaler", "fsr4"),
            ("display", "upscaler_quality", "performance"),
            ("display", "texture_detail", "half"),
            ("display", "ray_tracing", "off"),
            ("display", "ray_traced_reflections", "false"),
            ("display", "ray_traced_lighting", "false"),
            ("display", "ray_traced_shadows", "false"),
            ("display", "small_objects", "fewest"),
            ("display", "fog_smoothing", "off"),
            ("display", "frame_start", "anti_lag"),
            ("display", "depth_of_field", "false"),
        ];

        Button MakePresetBtn(string label, Action onClick, bool accent = false)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)FindResource(accent ? "PatriotBlueButton" : "SecondaryButton"),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 4),
                FontSize = 12
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        var presetRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var presetLabel = Txt("Find optimized settings (experimental):", 12.5, "Text.Secondary");
        presetLabel.VerticalAlignment = VerticalAlignment.Center;
        presetLabel.Margin = new Thickness(0, 0, 10, 4);
        presetRow.Children.Add(presetLabel);
        presetRow.Children.Add(MakePresetBtn("Auto (experimental)", () =>
        {
            var gpu = HardwareDetect.Current.Gpu;
            var vram = gpu.DedicatedMb;
            var (name, data) = vram >= 19000 ? ("Quality", PresetQuality())
                : vram >= 13500 ? ("Balanced", PresetBalanced())
                : vram >= 9500 ? ("Performance", PresetPerformance())
                : ("Low VRAM", PresetLowVram());
            ApplyPreset(name, data, $"Detected {gpu.Name} ({vram / 1024.0:0.0} GB VRAM) → applied {name} preset (experimental). Click Save to write to config.toml.");
        }, accent: true));
        presetRow.Children.Add(MakePresetBtn("Quality", () => ApplyPreset("Quality", PresetQuality())));
        presetRow.Children.Add(MakePresetBtn("Balanced", () => ApplyPreset("Balanced", PresetBalanced())));
        presetRow.Children.Add(MakePresetBtn("Performance", () => ApplyPreset("Performance", PresetPerformance())));
        presetRow.Children.Add(MakePresetBtn("Low VRAM", () => ApplyPreset("Low VRAM", PresetLowVram())));
        header.Children.Add(presetRow);

        var layout = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(header, 0);
        Grid.SetRow(tabBar, 1);
        var scroller = new ScrollViewer
        {
            Content = contentHost,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroller, 2);
        Grid.SetRow(statusText, 3);
        Grid.SetRow(footer, 4);

        layout.Children.Add(header);
        layout.Children.Add(tabBar);
        layout.Children.Add(scroller);
        layout.Children.Add(statusText);
        layout.Children.Add(footer);
        win.Content = layout;
        win.ShowDialog();
    }
}
