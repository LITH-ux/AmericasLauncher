// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Auto Mod Installer (Mods page): CarSutra: Mod Shop (WorldSmith/CarSutra).
/// Downloads carsutra.dll directly from the latest Forgejo release (never winmm.dll) and installs it
/// into the same runners' mods folders as World Smith Trainer VI.
/// </summary>
public partial class MainWindow
{
    private const string CarSutraApi = "https://git.gtahub.st/api/v1/repos/WorldSmith/CarSutra/releases/latest";
    private const string CarSutraPage = "https://git.gtahub.st/WorldSmith/CarSutra";
    private const string CarSutraFile = "carsutra.dll";

    private string? _carSutraLatestTag;
    private string? _carSutraLatestUrl;
    private bool _carSutraBusy;

    private static readonly string[] CarSutraRunnerIds =
    [
        RunnerIds.Darner,
        RunnerIds.Bogdy,
        RunnerIds.Vodka,
        RunnerIds.VodkaRdna,
        RunnerIds.VodkaContinued,
        RunnerIds.CnfCommunity,
        RunnerIds.Lmb,
        RunnerIds.CnfAmd,
        RunnerIds.Tequila,
        RunnerIds.WingVIn,
        RunnerIds.Suspect,
    ];

    private List<string> CarSutraInstalledRunners() =>
        CarSutraRunnerIds
            .Where(k => _config.CarSutraInstalled.ContainsKey(k) || File.Exists(Path.Combine(WorldSmithModsFolder(k), CarSutraFile)))
            .ToList();

    private void RefreshCarSutraPanel()
    {
        if (CarSutraInstallButton == null) return;
        var installed = CarSutraInstalledRunners();
        var hasUpdate = _carSutraLatestTag != null && installed.Any(k =>
            !_config.CarSutraInstalled.TryGetValue(k, out var tag)
            || !string.Equals(tag, _carSutraLatestTag, StringComparison.OrdinalIgnoreCase));

        CarSutraInstallButton.IsEnabled = !_carSutraBusy;
        CarSutraCheckButton.IsEnabled = !_carSutraBusy;
        CarSutraDeleteButton.IsEnabled = !_carSutraBusy && installed.Count > 0;

        CarSutraStatusText.Text = installed.Count == 0
            ? "Not installed for any runner."
            : "Installed for: " + string.Join(", ", installed.Select(k =>
                _config.CarSutraInstalled.TryGetValue(k, out var tag) && !string.IsNullOrWhiteSpace(tag)
                    ? $"{WorldSmithRunnerName(k)} ({tag})"
                    : WorldSmithRunnerName(k)));

        CarSutraLogText.Text = _carSutraBusy ? "Working..."
            : _carSutraLatestTag == null ? ""
            : hasUpdate ? $"Update available: {_carSutraLatestTag}"
            : installed.Count == 0 ? $"Latest version: {_carSutraLatestTag}"
            : $"Up to date ({_carSutraLatestTag}).";
    }

    private static (string Tag, string Url) CarSutraReadRelease(JsonElement release)
    {
        var tag = JsonText(release, "tag_name");
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (string.Equals(JsonText(asset, "name"), CarSutraFile, StringComparison.OrdinalIgnoreCase))
                    return (tag, JsonText(asset, "browser_download_url"));
            }
        }
        return (tag, "");
    }

    private async Task<bool> CarSutraFetchLatestAsync()
    {
        try
        {
            using var resp = await ApiHttp.GetAsync(CarSutraApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var (tag, url) = CarSutraReadRelease(doc.RootElement);
            if (tag.Length == 0 || url.Length == 0)
                throw new InvalidOperationException("the newest release has no carsutra.dll.");
            _carSutraLatestTag = tag;
            _carSutraLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            _carSutraLatestTag = null;
            _carSutraLatestUrl = null;
            LocBox.Show("Could not read the CarSutra: Mod Shop release page: " + ex.Message, "CarSutra: Mod Shop", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private async void CarSutraCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_carSutraBusy) return;
        _carSutraBusy = true;
        RefreshCarSutraPanel();
        try { await CarSutraFetchLatestAsync(); }
        finally { _carSutraBusy = false; }
        RefreshCarSutraPanel();
    }

    private void CarSutraGitHub_Click(object sender, RoutedEventArgs e) =>
        ExternalLink.Open(CarSutraPage);

    private void CarSutraDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_carSutraBusy) return;
        var installed = CarSutraInstalledRunners();
        if (installed.Count == 0) return;
        if (LocBox.Show("Delete carsutra.dll from: " + string.Join(", ", installed.Select(WorldSmithRunnerName)) + "? Other mods are not touched.",
                "CarSutra: Mod Shop", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        var errors = new List<string>();
        foreach (var key in installed)
        {
            try
            {
                ModPackage.Delete(WorldSmithModsFolder(key), CarSutraFile);
                _config.CarSutraInstalled.Remove(key);
            }
            catch (Exception ex) { errors.Add(WorldSmithRunnerName(key) + ": " + ex.Message); }
        }
        _configService.Save(_config);
        RefreshCarSutraPanel();
        RefreshModsPage();
        if (errors.Count > 0)
            LocBox.Show("Could not delete everything: " + string.Join("; ", errors), "CarSutra: Mod Shop", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private List<string>? CarSutraAskRunners(List<string> preselected)
    {
        CheckBox RunnerBox(BuiltInRunner runner) => new()
        {
            Content = runner.Title,
            IsChecked = preselected.Contains(runner.Id) && WorldSmithRunnerReady(runner.Id),
            IsEnabled = WorldSmithRunnerReady(runner.Id),
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 13,
            Foreground = ThemeBrushes.Get("Text.Primary")
        };

        var boxes = new List<(string Id, CheckBox Box)>
        {
            (RunnerIds.Darner, RunnerBox(BuiltInRunners.Darner)),
            (RunnerIds.Bogdy, RunnerBox(BuiltInRunners.Bogdy)),
            (RunnerIds.Vodka, RunnerBox(BuiltInRunners.Vodka)),
            (RunnerIds.VodkaRdna, RunnerBox(BuiltInRunners.VodkaRdna)),
            (RunnerIds.VodkaContinued, RunnerBox(BuiltInRunners.VodkaContinued)),
            (RunnerIds.CnfCommunity, RunnerBox(BuiltInRunners.CnfCommunity)),
            (RunnerIds.Lmb, RunnerBox(BuiltInRunners.Lmb)),
            (RunnerIds.CnfAmd, RunnerBox(BuiltInRunners.CnfAmd)),
            (RunnerIds.Tequila, RunnerBox(BuiltInRunners.Tequila)),
            (RunnerIds.WingVIn, RunnerBox(BuiltInRunners.WingVIn)),
            (RunnerIds.Suspect, RunnerBox(BuiltInRunners.Suspect)),
        };

        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("CarSutra: Mod Shop", 460, 620);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (boxes.All(b => b.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "CarSutra: Mod Shop", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };

        var items = new List<UIElement> { Txt("Install carsutra.dll into:", 14, "Text.Heading") };
        items.AddRange(boxes.Select(b => (UIElement)b.Box));
        win.Content = DialogLayout(items.ToArray(), ok, cancel);
        win.ShowDialog();
        if (!picked) return null;

        var chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Id).ToList();
        if (chosen.Contains(RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "CarSutra: Mod Shop");
        return chosen;
    }

    private async void CarSutraInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_carSutraBusy) return;
        if (_carSutraLatestTag == null || _carSutraLatestUrl == null)
        {
            _carSutraBusy = true;
            RefreshCarSutraPanel();
            try { await CarSutraFetchLatestAsync(); }
            finally { _carSutraBusy = false; }
            RefreshCarSutraPanel();
            if (_carSutraLatestTag == null || _carSutraLatestUrl == null) return;
        }

        var chosen = CarSutraAskRunners(CarSutraInstalledRunners());
        if (chosen == null || chosen.Count == 0) return;

        var enableDarnerMods = chosen.Contains(RunnerIds.Darner) &&
            NvReadSettings().GetValueOrDefault("DARNER_MODS") != "1" &&
            LocBox.Show("Enable mods for Darner? Darner will load every DLL in its mods folder the next time it starts.",
                "CarSutra: Mod Shop", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        _carSutraBusy = true;
        RefreshCarSutraPanel();
        var errors = new List<string>();
        try
        {
            var targets = chosen.ToDictionary(key => key, WorldSmithModsFolder);
            using var dll = await ModPackage.DownloadAsync(DownloadHttp, _carSutraLatestUrl!);
            foreach (var (key, folder) in targets)
            {
                try
                {
                    ModPackage.Install(dll, folder, CarSutraFile, WorldSmithModsFolder(key));
                    _config.CarSutraInstalled[key] = _carSutraLatestTag!;
                    if (key == RunnerIds.Darner && enableDarnerMods)
                        NvWriteSettings(new[] { ("DARNER_MODS", "1", "") });
                }
                catch (Exception ex) { errors.Add(WorldSmithRunnerName(key) + ": " + ex.Message); }
            }
            _configService.Save(_config);
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }
        finally { _carSutraBusy = false; }
        RefreshCarSutraPanel();
        RefreshModsPage();
        if (errors.Count > 0)
            LocBox.Show("Could not install CarSutra: Mod Shop: " + string.Join("; ", errors), "CarSutra: Mod Shop", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
