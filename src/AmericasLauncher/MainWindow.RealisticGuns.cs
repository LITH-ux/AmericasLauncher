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
/// Realistic Guns and Sounds (FnafguyBE/realistic-guns-by-back2back): a VISE mod adding dynamic gun sounds,
/// barrel smoke, real weapon names, and an in-game END sound menu. Downloads the NO_INSTALLER zip and extracts
/// it directly into each chosen runner's VISE folder.
/// </summary>
public partial class MainWindow
{
    private const string RealisticGunsPage = "https://github.com/FnafguyBE/realistic-guns-by-back2back";
    private const string RealisticGunsLatestApi = "https://api.github.com/repos/FnafguyBE/realistic-guns-by-back2back/releases/latest";

    private string? _realisticGunsLatestTag;
    private string? _realisticGunsLatestUrl;
    private bool _realisticGunsBusy;

    private static bool RealisticGunsIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "scripts", "real_guns_sound.luau"))
        || File.Exists(Path.Combine(exeDir, "scripts", "real_guns.luau"));

    private List<(ViseTarget T, string Dir)> RealisticGunsInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (RealisticGunsIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshRealisticGuns()
    {
        var rows = RealisticGunsInstalledRows();
        if (RealisticGunsStatusText != null)
            RealisticGunsStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (RealisticGunsDeleteButton != null)
            RealisticGunsDeleteButton.IsEnabled = rows.Count > 0 && !_realisticGunsBusy;
        if (RealisticGunsInstallButton != null)
            RealisticGunsInstallButton.IsEnabled = !_realisticGunsBusy;
        if (RealisticGunsCheckButton != null)
            RealisticGunsCheckButton.IsEnabled = !_realisticGunsBusy;
    }

    private async Task<bool> ResolveRealisticGunsLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, RealisticGunsLatestApi);
        req.Headers.UserAgent.ParseAdd("AmericasLauncher");
        using var resp = await VodkaSource.Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return false;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        string? url = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (name != null && name.Contains("NO_INSTALLER", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _realisticGunsLatestTag = tag;
        _realisticGunsLatestUrl = url;
        return true;
    }

    private async void RealisticGunsCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_realisticGunsBusy) return;
        _realisticGunsBusy = true;
        RefreshRealisticGuns();
        RealisticGunsLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveRealisticGunsLatestAsync())
                RealisticGunsLogText.Text = $"Latest release: {_realisticGunsLatestTag}";
            else
                RealisticGunsLogText.Text = "Could not find the NO_INSTALLER release ZIP on GitHub.";
        }
        catch (Exception ex) { RealisticGunsLogText.Text = "Check failed: " + ex.Message; }
        finally { _realisticGunsBusy = false; RefreshRealisticGuns(); }
    }

    private static string FindRealisticGunsRoot(string extractDir)
    {
        if (Directory.Exists(Path.Combine(extractDir, "scripts")) || Directory.Exists(Path.Combine(extractDir, "mods")))
            return extractDir;
        foreach (var sub in Directory.GetDirectories(extractDir))
        {
            if (Directory.Exists(Path.Combine(sub, "scripts")) || Directory.Exists(Path.Combine(sub, "mods")))
                return sub;
        }
        return extractDir;
    }

    private async void RealisticGunsInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_realisticGunsBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: ViseInstalledVersion(r.Dir!) != null
                || (r.T.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null))))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "Realistic Guns and Sounds", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise ? r.T.Runner.Title : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("Realistic Guns and Sounds", 420, 360);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Realistic Guns and Sounds", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Realistic Guns and Sounds into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : new List<(ViseTarget T, string Dir)>();
        if (picked.Count == 0) return;
        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "Realistic Guns and Sounds");

        _realisticGunsBusy = true;
        RefreshRealisticGuns();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-realguns-{Guid.NewGuid():N}");
        try
        {
            if (_realisticGunsLatestUrl == null && !await ResolveRealisticGunsLatestAsync())
            {
                RealisticGunsLogText.Text = "Could not find the NO_INSTALLER release ZIP on GitHub.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "realistic-guns.zip");
            RealisticGunsLogText.Text = $"Downloading {_realisticGunsLatestTag} (NO_INSTALLER)...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _realisticGunsLatestUrl!, zipPath, null, CancellationToken.None);
            var extractDir = Path.Combine(tmp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            var payload = FindRealisticGunsRoot(extractDir);

            foreach (var (_, dir) in picked)
            {
                foreach (var sub in new[] { "scripts", "mods", "plugins" })
                {
                    var srcSub = Path.Combine(payload, sub);
                    if (!Directory.Exists(srcSub)) continue;
                    var dstSub = Path.Combine(dir, sub);
                    Directory.CreateDirectory(dstSub);
                    foreach (var file in Directory.EnumerateFiles(srcSub, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(srcSub, file);
                        var dst = Path.Combine(dstSub, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(file, dst, overwrite: true);
                    }
                }
            }
            RealisticGunsLogText.Text = $"Installed {_realisticGunsLatestTag} into {picked.Count} runner(s).";
        }
        catch (Exception ex) { RealisticGunsLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _realisticGunsBusy = false;
            RefreshRealisticGuns();
        }
    }

    private void RealisticGunsDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = RealisticGunsInstalledRows();
        if (rows.Count == 0) return;
        foreach (var (_, dir) in rows)
        {
            foreach (var name in new[] { "real_guns.luau", "real_guns_sound.luau", "real_guns_smoke.luau" })
            {
                var p = Path.Combine(dir, "scripts", name);
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
            foreach (var folder in new[] { "real_guns", "real_guns_sound", "realistic_guns" })
            {
                var d = Path.Combine(dir, "scripts", folder);
                try { if (Directory.Exists(d)) Directory.Delete(d, recursive: true); } catch { }
            }
        }
        RealisticGunsLogText.Text = "Removed Realistic Guns and Sounds from installed runners.";
        RefreshRealisticGuns();
    }

    private void RealisticGunsGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(RealisticGunsPage);
}
