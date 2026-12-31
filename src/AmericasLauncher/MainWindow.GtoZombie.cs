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
/// GTO - Zombie Mod (gtomod/gtomod, Grand Theft Oxygen): a VISE zombie outbreak mod with 12 modes,
/// 3 quests (16 missions), 7 evolved zombies, and 4 native plugins. Downloads the release ZIP directly
/// and extracts only the mod files (scripts, plugins, assets) into each chosen runner's VISE folder
/// without running install.cmd or downloading VISE automatically.
/// </summary>
public partial class MainWindow
{
    private const string GtoZombiePage = "https://github.com/gtomod/gtomod";
    private const string GtoZombieLatestApi = "https://api.github.com/repos/gtomod/gtomod/releases/latest";

    private static readonly string[] GtoZombiePlugins =
    [
        "gto-profile.asi",
        "gto-limbs.asi",
        "gto-bodies.asi",
        "gto-phone.asi",
    ];

    private string? _gtoZombieLatestTag;
    private string? _gtoZombieLatestUrl;
    private bool _gtoZombieBusy;

    private static bool GtoZombieIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "scripts", "grand_theft_oxygen", "scripts", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "scripts", "grand_theft_oxygen", "main.luau"))
        || File.Exists(Path.Combine(exeDir, "plugins", "gto-bodies.asi"));

    private List<(ViseTarget T, string Dir)> GtoZombieInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (GtoZombieIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshGtoZombie()
    {
        var rows = GtoZombieInstalledRows();
        if (GtoZombieStatusText != null)
            GtoZombieStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (GtoZombieDeleteButton != null)
            GtoZombieDeleteButton.IsEnabled = rows.Count > 0 && !_gtoZombieBusy;
        if (GtoZombieInstallButton != null)
            GtoZombieInstallButton.IsEnabled = !_gtoZombieBusy;
        if (GtoZombieCheckButton != null)
            GtoZombieCheckButton.IsEnabled = !_gtoZombieBusy;
    }

    private async Task<bool> ResolveGtoZombieLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, GtoZombieLatestApi);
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
                if (name != null
                    && name.StartsWith("Grand-Theft-Oxygen-", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _gtoZombieLatestTag = tag;
        _gtoZombieLatestUrl = url;
        return true;
    }

    private async void GtoZombieCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_gtoZombieBusy) return;
        _gtoZombieBusy = true;
        RefreshGtoZombie();
        GtoZombieLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveGtoZombieLatestAsync())
                GtoZombieLogText.Text = $"Latest release: {_gtoZombieLatestTag}";
            else
                GtoZombieLogText.Text = "Could not find a release ZIP on GitHub.";
        }
        catch (Exception ex) { GtoZombieLogText.Text = "Check failed: " + ex.Message; }
        finally { _gtoZombieBusy = false; RefreshGtoZombie(); }
    }

    private async void GtoZombieInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_gtoZombieBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: ViseInstalledVersion(r.Dir!) != null
                || (r.T.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null))))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "GTO - Zombie Mod", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise ? r.T.Runner.Title : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("GTO - Zombie Mod", 420, 360);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "GTO - Zombie Mod", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install GTO - Zombie Mod into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : new List<(ViseTarget T, string Dir)>();
        if (picked.Count == 0) return;
        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "GTO - Zombie Mod");

        _gtoZombieBusy = true;
        RefreshGtoZombie();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-gto-zombie-{Guid.NewGuid():N}");
        try
        {
            if (_gtoZombieLatestUrl == null && !await ResolveGtoZombieLatestAsync())
            {
                GtoZombieLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "gto-zombie.zip");
            GtoZombieLogText.Text = $"Downloading {_gtoZombieLatestTag} (~390 MB)...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _gtoZombieLatestUrl!, zipPath, null, CancellationToken.None);

            // Extract ONLY the grand_theft_oxygen/ mod package (skips install.cmd, bundled VISE, and setup/).
            GtoZombieLogText.Text = "Extracting mod scripts, plugins, and assets...";
            var gtoDir = Path.Combine(tmp, "grand_theft_oxygen");
            Directory.CreateDirectory(gtoDir);
            var fullOut = Path.GetFullPath(gtoDir) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var normalized = entry.FullName.Replace('\\', '/');
                    var marker = "/grand_theft_oxygen/";
                    var idx = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    string? rel = null;
                    if (idx >= 0) rel = normalized[(idx + marker.Length)..];
                    else if (normalized.StartsWith("grand_theft_oxygen/", StringComparison.OrdinalIgnoreCase))
                        rel = normalized["grand_theft_oxygen/".Length..];
                    if (string.IsNullOrEmpty(rel)) continue;

                    var dest = Path.GetFullPath(Path.Combine(gtoDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!dest.StartsWith(fullOut, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }

            foreach (var (_, dir) in picked)
            {
                // Keep the mod self-contained under scripts\grand_theft_oxygen (preserving vise.mod.json, scripts/, assets/, licenses/).
                var dstMod = Path.Combine(dir, "scripts", "grand_theft_oxygen");
                if (Directory.Exists(dstMod))
                    try { Directory.Delete(dstMod, recursive: true); } catch { }
                Directory.CreateDirectory(dstMod);
                foreach (var file in Directory.EnumerateFiles(gtoDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(gtoDir, file);
                    var dst = Path.Combine(dstMod, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(file, dst, overwrite: true);
                }

                // Also place the 4 native .asi plugins directly in <runner>\plugins so VISE loads them reliably.
                var srcPlugins = Path.Combine(gtoDir, "plugins");
                if (Directory.Exists(srcPlugins))
                {
                    var dstPlugins = Path.Combine(dir, "plugins");
                    Directory.CreateDirectory(dstPlugins);
                    foreach (var file in Directory.EnumerateFiles(srcPlugins, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(srcPlugins, file);
                        var dst = Path.Combine(dstPlugins, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(file, dst, overwrite: true);
                    }
                }
            }
            GtoZombieLogText.Text = $"Installed {_gtoZombieLatestTag} into {picked.Count} runner(s). Press HOME to start/stop, END for settings.";
        }
        catch (Exception ex) { GtoZombieLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _gtoZombieBusy = false;
            RefreshGtoZombie();
        }
    }

    private void GtoZombieDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = GtoZombieInstalledRows();
        if (rows.Count == 0) return;
        if (LocBox.Show($"Remove GTO - Zombie Mod from {string.Join(", ", rows.Select(r => r.T.Runner.Title))}?",
                "GTO - Zombie Mod", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var (_, dir) in rows)
        {
            var modDir = Path.Combine(dir, "scripts", "grand_theft_oxygen");
            try { if (Directory.Exists(modDir)) Directory.Delete(modDir, recursive: true); } catch { }
            foreach (var asi in GtoZombiePlugins)
            {
                var p = Path.Combine(dir, "plugins", asi);
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
        }
        GtoZombieLogText.Text = "Removed GTO - Zombie Mod from installed runners.";
        RefreshGtoZombie();
    }

    private void GtoZombieGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(GtoZombiePage);
}
