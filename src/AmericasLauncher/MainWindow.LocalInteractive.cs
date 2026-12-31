// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Auto Mod Installer (Mods page): Local-Interactive (Kindeeer/Local-Interactive, formerly Local Achievements).
/// Installs mods\local_achievements.dll (and optionally mods\local_achievements.pak for map photos) directly
/// into the chosen runners' mods folders. Never deletes mods\Local-interactives\ (player progress/settings).
/// </summary>
public partial class MainWindow
{
    private const string LocalInteractiveApi = "https://api.github.com/repos/Kindeeer/Local-Interactive/releases/latest";
    private const string LocalInteractivePage = "https://github.com/Kindeeer/Local-Interactive";
    private const string LocalInteractiveDll = "local_achievements.dll";
    private const string LocalInteractivePak = "local_achievements.pak";

    private string? _localInteractiveLatestTag;
    private string? _localInteractiveZipUrl;
    private string? _localInteractivePakUrl;
    private bool _localInteractiveBusy;

    private List<string> LocalInteractiveInstalledRunners() =>
        CarSutraRunnerIds
            .Where(k => _config.LocalInteractiveInstalled.ContainsKey(k)
                        || File.Exists(Path.Combine(WorldSmithModsFolder(k), LocalInteractiveDll)))
            .ToList();

    private void RefreshLocalInteractive()
    {
        if (LocalInteractiveInstallButton == null) return;
        var installed = LocalInteractiveInstalledRunners();
        var hasUpdate = _localInteractiveLatestTag != null && installed.Any(k =>
            !_config.LocalInteractiveInstalled.TryGetValue(k, out var tag)
            || !string.Equals(tag, _localInteractiveLatestTag, StringComparison.OrdinalIgnoreCase));

        LocalInteractiveInstallButton.IsEnabled = !_localInteractiveBusy;
        LocalInteractiveCheckButton.IsEnabled = !_localInteractiveBusy;
        LocalInteractiveDeleteButton.IsEnabled = !_localInteractiveBusy && installed.Count > 0;

        LocalInteractiveStatusText.Text = installed.Count == 0
            ? "Not installed for any runner."
            : "Installed for: " + string.Join(", ", installed.Select(k =>
                _config.LocalInteractiveInstalled.TryGetValue(k, out var tag) && !string.IsNullOrWhiteSpace(tag)
                    ? $"{WorldSmithRunnerName(k)} ({tag})"
                    : WorldSmithRunnerName(k)));

        LocalInteractiveLogText.Text = _localInteractiveBusy ? "Working..."
            : _localInteractiveLatestTag == null ? ""
            : hasUpdate ? $"Update available: {_localInteractiveLatestTag}"
            : installed.Count == 0 ? $"Latest version: {_localInteractiveLatestTag}"
            : $"Up to date ({_localInteractiveLatestTag}).";
    }

    private async Task<bool> ResolveLocalInteractiveLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, LocalInteractiveApi);
        req.Headers.UserAgent.ParseAdd("AmericasLauncher");
        using var resp = await VodkaSource.Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return false;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = JsonText(root, "tag_name");
        string? zipUrl = null;
        string? pakUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = JsonText(a, "name");
                var url = JsonText(a, "browser_download_url");
                if (name.StartsWith("local-interactive-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    zipUrl = url;
                else if (string.Equals(name, LocalInteractivePak, StringComparison.OrdinalIgnoreCase))
                    pakUrl = url;
            }
        }
        if (string.IsNullOrWhiteSpace(zipUrl)) return false;
        _localInteractiveLatestTag = tag;
        _localInteractiveZipUrl = zipUrl;
        _localInteractivePakUrl = pakUrl;
        return true;
    }

    private async void LocalInteractiveCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_localInteractiveBusy) return;
        _localInteractiveBusy = true;
        RefreshLocalInteractive();
        LocalInteractiveLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveLocalInteractiveLatestAsync())
                LocalInteractiveLogText.Text = $"Latest release: {_localInteractiveLatestTag}";
            else
                LocalInteractiveLogText.Text = "Could not find a release ZIP on GitHub.";
        }
        catch (Exception ex) { LocalInteractiveLogText.Text = "Check failed: " + ex.Message; }
        finally { _localInteractiveBusy = false; RefreshLocalInteractive(); }
    }

    private async void LocalInteractiveInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_localInteractiveBusy) return;
        var available = CarSutraRunnerIds
            .Select(id => (Id: id, Name: WorldSmithRunnerName(id), ModsDir: WorldSmithModsFolder(id)))
            .Where(r => !string.IsNullOrWhiteSpace(r.ModsDir) && Directory.Exists(Path.GetDirectoryName(r.ModsDir)!))
            .ToList();
        if (available.Count == 0)
        {
            LocBox.Show("Install a supported runner first.", "Local-Interactive", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = available.Select(r => (r.Id, r.Name, r.ModsDir, Box: new CheckBox
        {
            Content = r.Name,
            IsChecked = _config.LocalInteractiveInstalled.ContainsKey(r.Id) || File.Exists(Path.Combine(r.ModsDir, LocalInteractiveDll)),
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pakBox = new CheckBox
        {
            Content = "Also download photo pack (local_achievements.pak, ~380 MB)",
            IsChecked = true,
            Margin = new Thickness(0, 12, 0, 0),
        };

        var pickedFlag = false;
        var win = NewDialog("Local-Interactive", 460, 430);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Local-Interactive", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Local-Interactive into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        panel.Children.Add(pakBox);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();

        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).ToList() : [];
        if (picked.Count == 0) return;
        if (picked.Any(p => p.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "Local-Interactive");

        var includePak = pakBox.IsChecked == true;
        _localInteractiveBusy = true;
        RefreshLocalInteractive();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-local-interactive-{Guid.NewGuid():N}");
        try
        {
            if (_localInteractiveZipUrl == null && !await ResolveLocalInteractiveLatestAsync())
            {
                LocalInteractiveLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "local-interactive.zip");
            LocalInteractiveLogText.Text = $"Downloading {_localInteractiveLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _localInteractiveZipUrl!, zipPath, null, CancellationToken.None);

            var extractDir = Path.Combine(tmp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            var dllSrc = Directory.EnumerateFiles(extractDir, LocalInteractiveDll, SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new FileNotFoundException($"{LocalInteractiveDll} was not found in the archive.");

            string? pakPath = null;
            if (includePak && !string.IsNullOrWhiteSpace(_localInteractivePakUrl))
            {
                LocalInteractiveLogText.Text = "Downloading photo pack (local_achievements.pak, ~380 MB)...";
                pakPath = Path.Combine(tmp, LocalInteractivePak);
                await ReleaseDownload.DownloadAsync(VodkaSource.Http, _localInteractivePakUrl!, pakPath, null, CancellationToken.None);
            }

            foreach (var r in picked)
            {
                Directory.CreateDirectory(r.ModsDir);
                File.Copy(dllSrc, Path.Combine(r.ModsDir, LocalInteractiveDll), overwrite: true);
                if (pakPath != null && File.Exists(pakPath))
                    File.Copy(pakPath, Path.Combine(r.ModsDir, LocalInteractivePak), overwrite: true);
                _config.LocalInteractiveInstalled[r.Id] = _localInteractiveLatestTag ?? "installed";
            }
            _configService.Save(_config);
            LocalInteractiveLogText.Text = $"Installed {_localInteractiveLatestTag} into {picked.Count} runner(s).";
        }
        catch (Exception ex) { LocalInteractiveLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _localInteractiveBusy = false;
            RefreshLocalInteractive();
        }
    }

    private void LocalInteractiveDelete_Click(object sender, RoutedEventArgs e)
    {
        var installed = LocalInteractiveInstalledRunners();
        if (installed.Count == 0) return;
        if (LocBox.Show(
                $"Remove Local-Interactive DLL (and photo pack if present) from {string.Join(", ", installed.Select(WorldSmithRunnerName))}?\n\n" +
                "Your progress in mods\\Local-interactives is kept.",
                "Local-Interactive", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        foreach (var id in installed)
        {
            var modsDir = WorldSmithModsFolder(id);
            var dll = Path.Combine(modsDir, LocalInteractiveDll);
            var pak = Path.Combine(modsDir, LocalInteractivePak);
            try { if (File.Exists(dll)) File.Delete(dll); } catch { }
            try { if (File.Exists(pak)) File.Delete(pak); } catch { }
            _config.LocalInteractiveInstalled.Remove(id);
        }
        _configService.Save(_config);
        LocalInteractiveLogText.Text = "Removed Local-Interactive from installed runners (progress kept).";
        RefreshLocalInteractive();
    }

    private void LocalInteractiveGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(LocalInteractivePage);
}
