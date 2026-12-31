// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Mods page: Leonida Exchange. Works like other VISE mods: Install opens a dialog listing installed
/// VISE-capable runners (with VISE required notice), Update brings installed copies to the newest release,
/// Delete (icon only) removes only the files the launcher installed and restores replaced files.
/// </summary>
public partial class MainWindow
{
    private readonly LeonidaService _leonida = new(new LeonidaManifestStore(ModInstallRecords.Root));

    private static readonly BuiltInRunner[] LeonidaCompatibilityRunners =
    [
        BuiltInRunners.Vodka, BuiltInRunners.VodkaRdna, BuiltInRunners.VodkaContinued,
        BuiltInRunners.CnfCommunity, BuiltInRunners.Lmb, BuiltInRunners.CnfAmd,
        BuiltInRunners.MiniXs, BuiltInRunners.CnfGimzzy, BuiltInRunners.ReVictory,
        BuiltInRunners.Darner, BuiltInRunners.Bogdy, BuiltInRunners.Tequila, BuiltInRunners.Suspect,
    ];

    public static string LeonidaCompatibility =>
        "Works with: " + string.Join(", ", LeonidaCompatibilityRunners.Select(runner => runner.Title));

    private List<ViseTarget> LeonidaUsableRunners() =>
        ViseTargets().Where(ViseRunnerInstalled).ToList();

    private List<LeonidaManifest> InstalledLeonidaManifests() =>
        ViseTargets()
            .Select(target => _leonida.LoadManifest(target.Runner.Id))
            .OfType<LeonidaManifest>()
            .ToList();

    private bool _lxBusy;

    private static bool LeonidaHasVise(ViseTarget t, string dir) =>
        ViseInstalledVersion(dir) != null
        || (t.Runner.Id == RunnerIds.Suspect
            && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null));

    private void RefreshLeonidaPanel()
    {
        if (LeonidaInstallButton == null) return;
        var installed = InstalledLeonidaManifests();
        LeonidaInstallButton.IsEnabled = !_lxBusy;
        LeonidaUpdateButton.IsEnabled = !_lxBusy && installed.Count > 0;
        LeonidaDeleteButton.IsEnabled = !_lxBusy && installed.Count > 0;
        LeonidaRunnersText.Text = installed.Count == 0
            ? "Not installed for any runner."
            : "Installed for: " + string.Join(", ", installed.Select(m => $"{BuiltInRunners.TitleFor(m.RunnerId)} ({m.Tag})"));
        if (_lxBusy) LeonidaStatusText.Text = "Working...";
        else LeonidaStatusText.Text = installed.Count == 0 ? "Vise Mod must be installed in the runner first." : "";
    }

    private async void LeonidaInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_lxBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: LeonidaHasVise(r.T, r.Dir!), Existing: _leonida.LoadManifest(r.T.Runner.Id) != null))
            .ToList();
        if (installed.Count == 0)
        {
            LocBox.Show("No installed VISE-capable runner was found on this computer.", "Leonida Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner. Leonida Exchange requires Vise Mod.", "Leonida Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise
                ? (r.Existing ? $"{r.T.Runner.Title} (installed - update)" : r.T.Runner.Title)
                : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            IsChecked = r.Vise && r.Existing,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();

        var pickedFlag = false;
        var win = NewDialog("Leonida Exchange", 440, Math.Min(520, 230 + rows.Count * 28));
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Leonida Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };

        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Leonida Exchange into:", 14, "Text.Heading"));
        var notice = Txt("VISE Mod is required. Only runners with VISE installed can be selected.", 12, "Text.Muted");
        notice.Margin = new Thickness(0, 4, 0, 8);
        notice.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(notice);
        foreach (var r in rows) panel.Children.Add(r.Box);

        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();

        var picked = pickedFlag
            ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList()
            : new List<ViseTarget>();
        if (picked.Count == 0) return;
        if (picked.Any(p => p.Runner.Id == RunnerIds.WingVIn))
            WarnWingVInModSupport(title: "Leonida Exchange");

        await LeonidaInstallAsync(picked);
    }

    /// <summary>Installs the newest release into each runner (Install and Update both use this).</summary>
    private async Task LeonidaInstallAsync(IEnumerable<ViseTarget> runners)
    {
        if (_lxBusy) return;
        var list = runners.ToList();
        if (list.Count == 0) return;
        if (BlockedByRunningGame()) return;
        _lxBusy = true;
        RefreshLeonidaPanel();
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AmericasLauncher");
            var release = await LeonidaService.LatestAsync(http);
            var work = Path.Combine(Path.GetTempPath(), "AmericasLauncher", "leonida");
            var package = await LeonidaService.DownloadAndExtractAsync(http, release, work, line =>
            {
                foreach (var target in list) _runnerLogs.Get(target.Runner.Id).Write(line);
            });
            var failures = new List<string>();
            foreach (var target in list)
            {
                var exe = target.ExePath;
                var dir = ViseRunnerDir(target);
                if (exe == null || dir == null || !File.Exists(exe)) continue;
                LeonidaStatusText.Text = $"Installing {release.Tag} for {target.Runner.Title}...";
                var (ok, detail) = await _leonida.InstallAsync(package, target.Runner.Id, dir, exe, release.Tag, _runnerLogs.Get(target.Runner.Id).Write);
                if (!ok) failures.Add($"{target.Runner.Title}:{Environment.NewLine}{detail}");
            }
            if (failures.Count > 0)
            {
                LocBox.Show(string.Join(Environment.NewLine + Environment.NewLine, failures),
                    "Leonida Exchange: install stopped", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            LocBox.Show("Leonida Exchange could not be installed:" + Environment.NewLine + ex.Message,
                "Leonida Exchange", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _lxBusy = false;
            RefreshLeonidaPanel();
        }
    }

    /// <summary>Update: the installed runners get the newest release.</summary>
    private async void LeonidaUpdate_Click(object sender, RoutedEventArgs e)
    {
        var runners = LeonidaUsableRunners()
            .Where(target => _leonida.LoadManifest(target.Runner.Id) != null)
            .ToList();
        if (runners.Count == 0)
        {
            LeonidaStatusText.Text = "Leonida Exchange: no installed runner was found to update.";
            return;
        }
        await LeonidaInstallAsync(runners);
    }

    private void LeonidaGitHub_Click(object sender, RoutedEventArgs e) =>
        ExternalLink.Open(LeonidaService.PageUrl);

    /// <summary>Delete: removes only the files the launcher installed and restores what it replaced. Saves and history stay.</summary>
    private void LeonidaDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_lxBusy) return;
        var installed = InstalledLeonidaManifests();
        if (installed.Count == 0) return;
        var titles = installed.Select(manifest => BuiltInRunners.TitleFor(manifest.RunnerId));
        if (LocBox.Show("Remove Leonida Exchange from: " + string.Join(", ", titles) +
                "? Files it added are deleted and files it replaced are restored. Saves and LeonidaExchange.history are kept.",
                "Leonida Exchange", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        var errors = new List<string>();
        foreach (var manifest in installed)
        {
            var name = BuiltInRunners.TitleFor(manifest.RunnerId);
            var target = ViseTargets().FirstOrDefault(r => r.Runner.Id == manifest.RunnerId);
            var exe = target?.ExePath;
            if (exe != null && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0)
            {
                errors.Add($"{name}: close the game first.");
                continue;
            }
            try
            {
                var message = "Leonida Exchange: " + _leonida.Delete(manifest.RunnerId);
                _runnerLogs.Get(manifest.RunnerId).Write(message);
            }
            catch (Exception ex) { errors.Add($"{name}: {ex.Message}"); }
        }
        RefreshLeonidaPanel();
        if (errors.Count > 0)
            LocBox.Show(string.Join(Environment.NewLine, errors), "Leonida Exchange", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
