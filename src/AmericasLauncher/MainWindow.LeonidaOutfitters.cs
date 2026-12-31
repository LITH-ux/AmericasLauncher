// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Leonida Outfitters (SirReborn/leonida-outfitters, formerly Wardrobe Studio):
/// NPC clothes, salon (hair, nails, make-up, piercings), and tattoos for story mode.
/// Uses the author's Install.bat build step; the extracted folder is kept under
/// Paths.Root\mods\leonida-outfitters so Uninstall.bat stays available.
/// </summary>
public partial class MainWindow
{
    private const string LeonidaOutfittersPage = "https://github.com/SirReborn/leonida-outfitters";
    private const string LeonidaOutfittersLatestApi = "https://api.github.com/repos/SirReborn/leonida-outfitters/releases/latest";

    private static string LeonidaOutfittersDir => Path.Combine(Paths.Root, "mods", "leonida-outfitters");

    private string? _leonidaOutfittersLatestTag;
    private string? _leonidaOutfittersLatestUrl;
    private bool _leonidaOutfittersBusy;

    private static bool LeonidaOutfittersIn(string exeDir)
    {
        foreach (var sub in new[] { "plugins", "mods", "scripts" })
        {
            var dir = Path.Combine(exeDir, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                if (Directory.EnumerateFileSystemEntries(dir)
                    .Any(p =>
                    {
                        var name = Path.GetFileName(p);
                        return name.Contains("leonida_outfitters", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("leonida-outfitters", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("wardrobe_studio", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("wardrobestudio", StringComparison.OrdinalIgnoreCase);
                    }))
                    return true;
            }
            catch { }
        }
        return false;
    }

    private List<(ViseTarget T, string Dir)> LeonidaOutfittersInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (LeonidaOutfittersIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshLeonidaOutfitters()
    {
        var rows = LeonidaOutfittersInstalledRows();
        var hasExtracted = Directory.Exists(LeonidaOutfittersDir) && FindInstallBat(LeonidaOutfittersDir) != null;
        if (LeonidaOutfittersStatusText != null)
            LeonidaOutfittersStatusText.Text = rows.Count == 0
                ? "Not installed for any runner."
                : "Installed for: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (LeonidaOutfittersDeleteButton != null)
            LeonidaOutfittersDeleteButton.IsEnabled = (rows.Count > 0 || hasExtracted) && !_leonidaOutfittersBusy;
        if (LeonidaOutfittersInstallButton != null)
            LeonidaOutfittersInstallButton.IsEnabled = !_leonidaOutfittersBusy;
        if (LeonidaOutfittersCheckButton != null)
            LeonidaOutfittersCheckButton.IsEnabled = !_leonidaOutfittersBusy;
    }

    private static string? FindInstallBat(string root)
    {
        if (!Directory.Exists(root)) return null;
        var direct = Path.Combine(root, "Install.bat");
        if (File.Exists(direct)) return direct;
        return Directory.EnumerateFiles(root, "Install.bat", SearchOption.AllDirectories).FirstOrDefault();
    }

    private async Task<bool> ResolveLeonidaOutfittersLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, LeonidaOutfittersLatestApi);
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
                if (name != null && name.StartsWith("leonida-outfitters-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _leonidaOutfittersLatestTag = tag;
        _leonidaOutfittersLatestUrl = url;
        return true;
    }

    private async void LeonidaOutfittersCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_leonidaOutfittersBusy) return;
        _leonidaOutfittersBusy = true;
        RefreshLeonidaOutfitters();
        LeonidaOutfittersLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveLeonidaOutfittersLatestAsync())
                LeonidaOutfittersLogText.Text = $"Latest stable release: {_leonidaOutfittersLatestTag}";
            else
                LeonidaOutfittersLogText.Text = "Could not find a release ZIP on GitHub.";
        }
        catch (Exception ex) { LeonidaOutfittersLogText.Text = "Check failed: " + ex.Message; }
        finally { _leonidaOutfittersBusy = false; RefreshLeonidaOutfitters(); }
    }

    private async void LeonidaOutfittersInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_leonidaOutfittersBusy) return;
        if (LocBox.Show(
                "Leonida Outfitters uses its own Install.bat builder (about 68 MB download, ~2.5 GB temporary space needed).\n\n" +
                "You will choose between Wardrobe Studio (free pause menu), Immersive (stores), or both in the installer window.\n\n" +
                "Close the game before continuing. Download and launch Install.bat?",
                "Leonida Outfitters", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
            return;

        _leonidaOutfittersBusy = true;
        RefreshLeonidaOutfitters();
        var tmpZip = Path.Combine(Path.GetTempPath(), $"leonida-outfitters-{Guid.NewGuid():N}.zip");
        try
        {
            if (_leonidaOutfittersLatestUrl == null && !await ResolveLeonidaOutfittersLatestAsync())
            {
                LeonidaOutfittersLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }
            LeonidaOutfittersLogText.Text = $"Downloading {_leonidaOutfittersLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _leonidaOutfittersLatestUrl!, tmpZip, null, CancellationToken.None);

            LeonidaOutfittersLogText.Text = "Extracting...";
            var target = LeonidaOutfittersDir;
            await Task.Run(() =>
            {
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.CreateDirectory(target);
                ZipFile.ExtractToDirectory(tmpZip, target, overwriteFiles: true);
            });

            var bat = FindInstallBat(target);
            if (bat == null)
            {
                LeonidaOutfittersLogText.Text = "Downloaded, but Install.bat was not found in the archive.";
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = bat,
                WorkingDirectory = Path.GetDirectoryName(bat)!,
                UseShellExecute = true,
            });
            LeonidaOutfittersLogText.Text = $"Opened Install.bat ({_leonidaOutfittersLatestTag}). Complete the setup in the installer window.";
        }
        catch (Exception ex) { LeonidaOutfittersLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
            _leonidaOutfittersBusy = false;
            RefreshLeonidaOutfitters();
        }
    }

    private void LeonidaOutfittersDelete_Click(object sender, RoutedEventArgs e)
    {
        var bat = FindInstallBat(LeonidaOutfittersDir);
        var uninstallBat = bat != null ? Path.Combine(Path.GetDirectoryName(bat)!, "Uninstall.bat") : null;
        if (uninstallBat != null && File.Exists(uninstallBat))
        {
            if (LocBox.Show("Run Leonida Outfitters Uninstall.bat to remove the mod cleanly from your runners?",
                    "Leonida Outfitters", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = uninstallBat,
                    WorkingDirectory = Path.GetDirectoryName(uninstallBat)!,
                    UseShellExecute = true,
                });
                LeonidaOutfittersLogText.Text = "Opened Uninstall.bat. Complete removal in the window.";
            }
            catch (Exception ex) { LeonidaOutfittersLogText.Text = "Could not start Uninstall.bat: " + ex.Message; }
            return;
        }

        if (Directory.Exists(LeonidaOutfittersDir))
        {
            if (LocBox.Show($"Delete the extracted Leonida Outfitters folder?\n{LeonidaOutfittersDir}",
                    "Leonida Outfitters", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try { Directory.Delete(LeonidaOutfittersDir, recursive: true); } catch { }
        }
        RefreshLeonidaOutfitters();
    }

    private void LeonidaOutfittersGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(LeonidaOutfittersPage);
}
