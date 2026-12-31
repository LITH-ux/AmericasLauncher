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
/// Leonida Patrol (Zockernext/Leonida-Patrol): a VISE police patrol mod with stations,
/// radio callouts, 10-codes, traffic stops, pursuits, arrests, and prison bookings.
/// </summary>
public partial class MainWindow
{
    private const string LeonidaPatrolPage = "https://git.gtahub.st/Zockernext/Leonida-Patrol";
    private const string LeonidaPatrolLatestApi = "https://git.gtahub.st/api/v1/repos/Zockernext/Leonida-Patrol/releases/latest";

    private string? _leonidaPatrolLatestTag;
    private string? _leonidaPatrolLatestUrl;
    private bool _leonidaPatrolBusy;

    private static bool LeonidaPatrolIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "scripts", "leonida_patrol.luau"));

    private List<(ViseTarget T, string Dir)> LeonidaPatrolInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (LeonidaPatrolIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshLeonidaPatrol()
    {
        var rows = LeonidaPatrolInstalledRows();
        if (LeonidaPatrolStatusText != null)
            LeonidaPatrolStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (LeonidaPatrolDeleteButton != null)
            LeonidaPatrolDeleteButton.IsEnabled = rows.Count > 0 && !_leonidaPatrolBusy;
        if (LeonidaPatrolInstallButton != null)
            LeonidaPatrolInstallButton.IsEnabled = !_leonidaPatrolBusy;
        if (LeonidaPatrolCheckButton != null)
            LeonidaPatrolCheckButton.IsEnabled = !_leonidaPatrolBusy;
    }

    private async Task<bool> ResolveLeonidaPatrolLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, LeonidaPatrolLatestApi);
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
                if (name != null && name.StartsWith("LeonidaPatrol-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _leonidaPatrolLatestTag = tag;
        _leonidaPatrolLatestUrl = url;
        return true;
    }

    private async void LeonidaPatrolCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_leonidaPatrolBusy) return;
        _leonidaPatrolBusy = true;
        RefreshLeonidaPatrol();
        LeonidaPatrolLogText.Text = "Checking for the latest release...";
        try
        {
            if (await ResolveLeonidaPatrolLatestAsync())
                LeonidaPatrolLogText.Text = $"Latest release: {_leonidaPatrolLatestTag}";
            else
                LeonidaPatrolLogText.Text = "Could not find a release ZIP.";
        }
        catch (Exception ex) { LeonidaPatrolLogText.Text = "Check failed: " + ex.Message; }
        finally { _leonidaPatrolBusy = false; RefreshLeonidaPatrol(); }
    }

    private async void LeonidaPatrolInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_leonidaPatrolBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: ViseInstalledVersion(r.Dir!) != null
                || (r.T.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null))))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "Leonida Patrol", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise ? r.T.Runner.Title : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("Leonida Patrol", 420, 360);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Leonida Patrol", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Leonida Patrol into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : new List<(ViseTarget T, string Dir)>();
        if (picked.Count == 0) return;
        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "Leonida Patrol");

        _leonidaPatrolBusy = true;
        RefreshLeonidaPatrol();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-leonida-patrol-{Guid.NewGuid():N}");
        try
        {
            if (_leonidaPatrolLatestUrl == null && !await ResolveLeonidaPatrolLatestAsync())
            {
                LeonidaPatrolLogText.Text = "Could not find a release ZIP.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "leonida-patrol.zip");
            LeonidaPatrolLogText.Text = $"Downloading {_leonidaPatrolLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _leonidaPatrolLatestUrl!, zipPath, null, CancellationToken.None);
            var extractDir = Path.Combine(tmp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            foreach (var (_, dir) in picked)
            {
                foreach (var sub in new[] { "scripts", "plugins", "mods" })
                {
                    var srcSub = Path.Combine(extractDir, sub);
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
            LeonidaPatrolLogText.Text = $"Installed {_leonidaPatrolLatestTag} into {picked.Count} runner(s).";
        }
        catch (Exception ex) { LeonidaPatrolLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _leonidaPatrolBusy = false;
            RefreshLeonidaPatrol();
        }
    }

    private void LeonidaPatrolDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = LeonidaPatrolInstalledRows();
        if (rows.Count == 0) return;
        if (LocBox.Show($"Remove Leonida Patrol from {string.Join(", ", rows.Select(r => r.T.Runner.Title))}?",
                "Leonida Patrol", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var (_, dir) in rows)
        {
            var script = Path.Combine(dir, "scripts", "leonida_patrol.luau");
            var assets = Path.Combine(dir, "scripts", "leonida_patrol");
            try { if (File.Exists(script)) File.Delete(script); } catch { }
            try { if (Directory.Exists(assets)) Directory.Delete(assets, recursive: true); } catch { }

            var libDir = Path.Combine(dir, "scripts", "lib");
            if (Directory.Exists(libDir))
            {
                foreach (var f in Directory.EnumerateFiles(libDir, "leonida_patrol_*.luau"))
                    try { File.Delete(f); } catch { }
            }

            foreach (var asi in new[] { "leonida_native.asi", "leonida_rs.asi", "leonida_ui.asi" })
            {
                var p = Path.Combine(dir, "plugins", asi);
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
        }
        LeonidaPatrolLogText.Text = "Removed Leonida Patrol from installed runners.";
        RefreshLeonidaPatrol();
    }

    private void LeonidaPatrolRepo_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(LeonidaPatrolPage);
}
