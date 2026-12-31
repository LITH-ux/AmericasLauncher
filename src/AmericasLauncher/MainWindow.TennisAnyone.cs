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
/// Tennis, Anyone? (JCdaLord/tennis-anyone): a VISE story mode mod adding playable tennis matches,
/// tournaments, spectators, scoreboards, and new stroke animations.
/// </summary>
public partial class MainWindow
{
    private const string TennisAnyonePage = "https://github.com/JCdaLord/tennis-anyone";
    private const string TennisAnyoneLatestApi = "https://api.github.com/repos/JCdaLord/tennis-anyone/releases/latest";

    private string? _tennisAnyoneLatestTag;
    private string? _tennisAnyoneLatestUrl;
    private bool _tennisAnyoneBusy;

    private static bool TennisAnyoneIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "scripts", "tennis_anyone.luau"));

    private List<(ViseTarget T, string Dir)> TennisAnyoneInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (TennisAnyoneIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshTennisAnyone()
    {
        var rows = TennisAnyoneInstalledRows();
        if (TennisAnyoneStatusText != null)
            TennisAnyoneStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (TennisAnyoneDeleteButton != null)
            TennisAnyoneDeleteButton.IsEnabled = rows.Count > 0 && !_tennisAnyoneBusy;
        if (TennisAnyoneInstallButton != null)
            TennisAnyoneInstallButton.IsEnabled = !_tennisAnyoneBusy;
        if (TennisAnyoneCheckButton != null)
            TennisAnyoneCheckButton.IsEnabled = !_tennisAnyoneBusy;
    }

    private async Task<bool> ResolveTennisAnyoneLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, TennisAnyoneLatestApi);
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
                if (name != null && name.StartsWith("tennis-anyone-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _tennisAnyoneLatestTag = tag;
        _tennisAnyoneLatestUrl = url;
        return true;
    }

    private async void TennisAnyoneCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_tennisAnyoneBusy) return;
        _tennisAnyoneBusy = true;
        RefreshTennisAnyone();
        TennisAnyoneLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveTennisAnyoneLatestAsync())
                TennisAnyoneLogText.Text = $"Latest release: {_tennisAnyoneLatestTag}";
            else
                TennisAnyoneLogText.Text = "Could not find a release ZIP on GitHub.";
        }
        catch (Exception ex) { TennisAnyoneLogText.Text = "Check failed: " + ex.Message; }
        finally { _tennisAnyoneBusy = false; RefreshTennisAnyone(); }
    }

    private async void TennisAnyoneInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_tennisAnyoneBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: ViseInstalledVersion(r.Dir!) != null
                || (r.T.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null))))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "Tennis, Anyone?", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise ? r.T.Runner.Title : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("Tennis, Anyone?", 420, 360);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Tennis, Anyone?", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Tennis, Anyone? into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : new List<(ViseTarget T, string Dir)>();
        if (picked.Count == 0) return;
        if (picked.Any(p => p.T.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "Tennis, Anyone?");

        _tennisAnyoneBusy = true;
        RefreshTennisAnyone();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-tennis-{Guid.NewGuid():N}");
        try
        {
            if (_tennisAnyoneLatestUrl == null && !await ResolveTennisAnyoneLatestAsync())
            {
                TennisAnyoneLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "tennis.zip");
            TennisAnyoneLogText.Text = $"Downloading {_tennisAnyoneLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _tennisAnyoneLatestUrl!, zipPath, null, CancellationToken.None);
            var extractDir = Path.Combine(tmp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            foreach (var (_, dir) in picked)
            {
                foreach (var sub in new[] { "scripts", "mods" })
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
            TennisAnyoneLogText.Text = $"Installed {_tennisAnyoneLatestTag} into {picked.Count} runner(s). Restart the game to load the new animations.";
        }
        catch (Exception ex) { TennisAnyoneLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _tennisAnyoneBusy = false;
            RefreshTennisAnyone();
        }
    }

    private void TennisAnyoneDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = TennisAnyoneInstalledRows();
        if (rows.Count == 0) return;
        foreach (var (_, dir) in rows)
        {
            TryDeletePath(Path.Combine(dir, "scripts", "tennis_anyone.luau"));
            TryDeletePath(Path.Combine(dir, "scripts", "lib", "tennis_swings.luau"));
            TryDeletePath(Path.Combine(dir, "scripts", "lib", "tennis_sounds.luau"));
            TryDeleteDir(Path.Combine(dir, "scripts", "tennis_anyone"));
            var addon = Path.Combine(dir, "mods", "stream", "addon");
            if (Directory.Exists(addon))
                foreach (var f in Directory.EnumerateFiles(addon, "tennis_anyone_*.zcd", SearchOption.TopDirectoryOnly))
                    TryDeletePath(f);
        }
        TennisAnyoneLogText.Text = "Removed Tennis, Anyone? from installed runners.";
        RefreshTennisAnyone();

        static void TryDeletePath(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
        static void TryDeleteDir(string d) { try { if (Directory.Exists(d)) Directory.Delete(d, recursive: true); } catch { } }
    }

    private void TennisAnyoneGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(TennisAnyonePage);
}
