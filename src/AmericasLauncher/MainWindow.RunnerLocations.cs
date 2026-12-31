// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow
{
    private string DarnerInstallFolder => Path.GetDirectoryName(StoragePaths.Executable(RunnerIds.Darner)) ?? "";
    private string ReVictoryInstallFolder => Path.GetDirectoryName(StoragePaths.Executable(RunnerIds.ReVictory)) ?? "";

    // A stale game-folder setting should not send a new download back into the game.
    private string SingleFileInstallFolder(string id, string configured, string exe)
    {
        if (RunnerInstallPaths.HasSharedRoot && (string.IsNullOrWhiteSpace(configured)
            || (Path.IsPathFullyQualified(configured) && Path.IsPathFullyQualified(_config.GameFolder)
                && Path.GetFullPath(configured).TrimEnd('\\', '/').Equals(Path.GetFullPath(_config.GameFolder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
                && !File.Exists(Path.Combine(configured, exe)))))
            return RunnerInstallPaths.SharedOrExisting(RunnerService.CustomRunnersRoot, id, id);
        return configured;
    }

    private string SingleFileWorkingFolder(string exe)
    {
        var folder = Path.GetDirectoryName(exe) ?? "";
        if (File.Exists(Path.Combine(folder, "game_scarlett_master.exe"))) return folder;
        if (File.Exists(_config.GameExe) && Path.GetDirectoryName(_config.GameExe) is { } game) return game;
        return Directory.Exists(_config.GameFolder) ? _config.GameFolder : folder;
    }

    private void ManageRunnerLocations_Click(object sender, RoutedEventArgs e) => ShowRunnerLocations();

    private void PreserveLegacyRunnerLocations()
    {
        if (string.IsNullOrWhiteSpace(RunnerService.CustomRunnersRoot)) return;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var targets = _runnerRegistry.Cards.SelectMany(card => RunnerLocationCatalog.For(card, StoragePaths, _config.GameFolder)).ToArray();
        var changed = false;
        foreach (var target in targets)
        {
            var legacy = RunnerInstallPaths.LegacyDedicated(target.Key, Paths.DataHome, local);
            if (legacy == null || target.SingleFile != null || RunnerInstallPaths.TryGet(target.Key, out _) ||
                !target.Folder.Equals(RunnerInstallPaths.DefaultDedicated(legacy), StringComparison.OrdinalIgnoreCase) ||
                RunnerDirectoryDiscovery.Matches(target.Folder, target) || !RunnerDirectoryDiscovery.Matches(legacy, target)) continue;
            _storage.SetInstallFolder(target.Key, legacy);
            changed = true;
        }
        if (!changed) return;
        try { _configService.SaveOrThrow(_config); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the detected paths active for this session if settings cannot be saved.
            System.Diagnostics.Debug.WriteLine("Could not save detected runner locations: " + ex.Message);
        }
    }

    private bool ConfirmFirstInstallLocation(string id) => true;


    private string? ResolveRunnerLocationSelection(string folder, RunnerLocationTarget target, bool sharedParent = false)
    {
        if (RunnerLocationSelection.SharedFolder(folder, RunnerService.CustomRunnersRoot, target, sharedParent) is not { } shared)
            return folder;
        return LocBox.Show("Use this runner's folder inside the shared Runners folder?\n\n" + shared,
            "Runner locations", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes ? shared : null;
    }

    private void ShowRunnerLocations(string? first = null)
    {
        if (!CanChangeInstall()) return;
        var win = NewDialog("Runner locations", 740, 570);
        win.MinWidth = 500;
        win.MinHeight = 440;
        var cards = _runnerRegistry.Cards.OrderBy(c => c.Title).ToList();
        // The theme's closed ComboBox presenter needs an explicit item template.
        static DataTemplate TextTemplate(string property)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(property));
            return new DataTemplate { VisualTree = text };
        }
        var runner = new ComboBox { ItemsSource = cards, ItemTemplate = TextTemplate(nameof(RunnerCard.Title)), Margin = new Thickness(0, 4, 0, 10) };
        var variant = new ComboBox { ItemTemplate = TextTemplate(nameof(RunnerLocationTarget.Label)), Margin = new Thickness(0, 4, 0, 10) };
        var path = new TextBox { Margin = new Thickness(0, 4, 8, 10), MinWidth = 100 };
        var browse = new Button { Content = "Browse…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 4, 0, 10) };
        var paths = new ListBox { MinHeight = 95, Margin = new Thickness(0, 4, 0, 6) };
        var resultsHeading = new TextBlock { FontWeight = FontWeights.SemiBold, Visibility = Visibility.Collapsed };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var save = new Button { Content = "Save location", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var reset = new Button { Content = "Remove override", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var move = new Button { Content = "Move existing…", IsEnabled = false, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Close", Padding = new Thickness(12, 5, 12, 5) };
        var layout = new Grid { Margin = new Thickness(20) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var fields = new StackPanel();
        fields.Children.Add(new TextBlock { Text = "Choose a runner" });
        fields.Children.Add(runner);
        fields.Children.Add(new TextBlock { Text = "Installation type" });
        fields.Children.Add(variant);
        fields.Children.Add(new TextBlock { Text = "Install folder", ToolTip = "Choose an individual install folder or the shared Runners folder." });
        var pathRow = new Grid();
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(browse, 1);
        pathRow.Children.Add(path);
        pathRow.Children.Add(browse);
        fields.Children.Add(pathRow);
        var sharedParent = new CheckBox { Content = "Selected folder is a shared parent for runners", Margin = new Thickness(0, 0, 0, 8) };
        fields.Children.Add(sharedParent);
        layout.Children.Add(fields);
        var results = new DockPanel();
        DockPanel.SetDock(resultsHeading, Dock.Top);
        DockPanel.SetDock(status, Dock.Top);
        results.Children.Add(resultsHeading);
        results.Children.Add(status);
        results.Children.Add(paths);
        Grid.SetRow(results, 1);
        layout.Children.Add(results);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(save);
        buttons.Children.Add(move);
        buttons.Children.Add(reset);
        buttons.Children.Add(close);
        Grid.SetRow(buttons, 2);
        layout.Children.Add(buttons);
        win.Content = layout;

        CancellationTokenSource? search = null;
        RunnerLocationTarget? Current() => variant.SelectedItem as RunnerLocationTarget;
        void Search()
        {
            paths.Items.Clear();
            resultsHeading.Visibility = Visibility.Collapsed;
            paths.Visibility = Visibility.Collapsed;
            if (Current() is not { } target)
            {
                path.Text = "";
                status.Text = Localizer.T("No install folder is available for this selection.");
                return;
            }
            path.Text = target.Folder;
            var title = (runner.SelectedItem as RunnerCard)?.Title ?? target.Label;
            void ShowSearchState(bool searching)
            {
                var presentation = RunnerLocationSearchText.For(title, paths.Items.Count, searching);
                resultsHeading.Text = presentation.Heading ?? "";
                resultsHeading.Visibility = presentation.Heading == null ? Visibility.Collapsed : Visibility.Visible;
                paths.Visibility = presentation.Heading == null ? Visibility.Collapsed : Visibility.Visible;
                status.Text = presentation.Status;
            }
            ShowSearchState(searching: true);
            var cancellation = new CancellationTokenSource();
            search = cancellation;
            var token = cancellation.Token;
            _ = Task.Run(() =>
            {
                try
                {
                    var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    RunnerDirectoryDiscovery.Search(target, RunnerDirectoryDiscovery.Roots(target), folder =>
                    {
                        if (!found.Add(folder)) return;
                        win.Dispatcher.BeginInvoke(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            paths.Items.Add(folder);
                            ShowSearchState(searching: true);
                        });
                    }, token);
                    win.Dispatcher.BeginInvoke(() =>
                    {
                        if (!token.IsCancellationRequested) ShowSearchState(searching: false);
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    win.Dispatcher.BeginInvoke(() => { if (!token.IsCancellationRequested) status.Text = "Search stopped: " + ex.Message; });
                }
                finally { cancellation.Dispose(); }
            });
        }

        // A completed search may already have disposed its token source.
        void CancelSearch()
        {
            if (search == null) return;
            try { search.Cancel(); } catch (ObjectDisposedException) { }
            search = null;
        }
        void SelectRunner()
        {
            CancelSearch();
            variant.ItemsSource = runner.SelectedItem is RunnerCard card
                ? RunnerLocationCatalog.For(card, StoragePaths, _config.GameFolder) : null;
            variant.SelectedIndex = runner.SelectedItem is RunnerCard { RunnerId: RunnerIds.Bogdy } && RunnerService.BogdyNvidia
                ? 1 : variant.Items.Count > 0 ? 0 : -1;
        }
        runner.SelectionChanged += (_, _) => SelectRunner();
        variant.SelectionChanged += (_, _) =>
        {
            CancelSearch();
            move.IsEnabled = Current() is { } target && CanMoveLocation(target);
            Search();
        };
        paths.SelectionChanged += (_, _) => { if (paths.SelectedItem is string folder) path.Text = folder; };
        move.Click += async (_, _) =>
        {
            if (Current() is not { } target || runner.SelectedItem is not RunnerCard card) return;
            if (await MoveSelectedRunnerLocation(card, target, sharedParent.IsChecked == true))
            {
                CancelSearch();
                SelectRunner();
            }
        };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Choose the install folder", InitialDirectory = GetFolderDialogInitialDirectory(path.Text) };
            if (dialog.ShowDialog(win) == true) path.Text = dialog.FolderName;
        };
        save.Click += (_, _) =>
        {
            if (Current() is not { } target || !CanChangeInstall()) return;
            try
            {
                if (!RunnerInstallPaths.IsValid(path.Text.Trim())) throw new IOException("Choose a full folder path below the drive root.");
                var selected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Text.Trim()));
                var folder = ResolveRunnerLocationSelection(selected, target, sharedParent.IsChecked == true);
                if (folder == null) return;
                FolderTransfer.CheckPath(folder);
                if (File.Exists(folder)) throw new IOException("Choose a folder, not a file.");
                var same = RunnerInstallPaths.TryGet(target.Key, out var saved) &&
                    string.Equals(folder, Path.TrimEndingDirectorySeparator(saved), StringComparison.OrdinalIgnoreCase);
                foreach (var card in _runnerRegistry.Cards)
                foreach (var other in RunnerLocationCatalog.For(card, StoragePaths, _config.GameFolder))
                {
                    if (other.Key.Equals(target.Key, StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(other.Folder)) continue;
                    if (LocationsOverlap(folder, target.SingleFile, other.Folder, other.SingleFile))
                        throw new IOException("This location overlaps " + card.Title + " (" + other.Label + "). Choose a separate folder.");
                }
                var existing = RunnerDirectoryDiscovery.Matches(folder, target);

                var gameFolder = target.SingleFile != null && File.Exists(Path.Combine(folder, "game_scarlett_master.exe"));
                if (!existing && !gameFolder && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                    throw new IOException("This folder contains other files. Choose an empty folder or an existing matching installation.");
                if (!same && existing && LocBox.Show("Use this existing installation? Future updates may change its files.\n\n" + folder,
                        "Runner locations", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                SaveRunnerLocation((RunnerCard)runner.SelectedItem, target, folder, protect: !same && (existing || gameFolder));
                path.Text = folder;
                status.Text = "Location saved. Existing files were left in place.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                LocBox.Show(ex.Message, "Runner locations", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        reset.Click += (_, _) =>
        {
            if (Current() is not { } target || !CanChangeInstall()) return;
            try
            {
                SaveRunnerLocation((RunnerCard)runner.SelectedItem, target, null, protect: false);
                SelectRunner();
                status.Text = "Override removed. The previous configured or default location is in use.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LocBox.Show(ex.Message, "Runner locations", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        close.Click += (_, _) => win.Close();
        win.Closed += (_, _) => CancelSearch();
        runner.SelectedItem = cards.FirstOrDefault(c => c.RunnerId == first) ?? cards.FirstOrDefault();
        win.ShowDialog();
    }

    private static bool LocationsOverlap(string first, string? firstFile, string second, string? secondFile)
    {
        static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        static bool Within(string child, string parent) => child.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        var a = Full(first);
        var b = Full(second);
        if (firstFile != null && secondFile != null)
            return a.Equals(b, StringComparison.OrdinalIgnoreCase) && firstFile.Equals(secondFile, StringComparison.OrdinalIgnoreCase);
        if (firstFile != null) return Within(a, b);
        if (secondFile != null) return Within(b, a);
        return Within(a, b) || Within(b, a);
    }

    private void SaveRunnerLocation(RunnerCard card, RunnerLocationTarget target, string? folder, bool protect, bool refresh = true)
    {
        var previous = _config.RunnerInstallFolders;
        var playerFolders = new List<string>(_config.PlayerRunnerFolders);
        var links = new Dictionary<string, string>(RunnerService.Linked, StringComparer.OrdinalIgnoreCase);
        var miniLink = _config.MiniXsLinkedDir;
        var cnfTags = (_config.CnfTag, _config.CnfCommunityTag, _config.CnfAmdTag, _config.CnfGimzzyTag);
        var darner = (_config.DarnerFolder, _config.DarnerTag, _config.LauncherInstalledDarnerExe);
        var revi = (_config.ReVIctoryFolder, _config.ReVIctoryTag, _config.LauncherInstalledReVIctoryExe);
        try
        {
            _storage.SetInstallFolder(target.Key, folder);
            var id = card.RunnerId;
            if (folder != null)
            {
                if (card.Profile is { } profile && RunnerService.LinkedExe(profile) != null) _storage.SetLinkedRunner(profile, null);
                if (id == RunnerIds.MiniXs) MiniXsService.LinkedDir = _config.MiniXsLinkedDir = "";
                if (id == RunnerIds.Darner && protect) (_config.DarnerTag, _config.LauncherInstalledDarnerExe) = ("manual", "");
                if (id == RunnerIds.ReVictory && protect) (_config.ReVIctoryTag, _config.LauncherInstalledReVIctoryExe) = ("manual", "");
                if (target.Cnf is { } cnf && protect) SetCnfTag(cnf, "manual");
                if (protect) _storage.RememberPlayerFolder(folder);
            }
            _configService.SaveOrThrow(_config);
        }
        catch
        {
            _config.RunnerInstallFolders = previous;
            RunnerInstallPaths.Configure(previous);
            _config.PlayerRunnerFolders = playerFolders;
            RunnerService.Linked.Clear();
            foreach (var (key, value) in links) RunnerService.Linked[key] = value;
            _config.LinkedRunners = new Dictionary<string, string>(links);
            MiniXsService.LinkedDir = _config.MiniXsLinkedDir = miniLink;
            (_config.CnfTag, _config.CnfCommunityTag, _config.CnfAmdTag, _config.CnfGimzzyTag) = cnfTags;
            (_config.DarnerFolder, _config.DarnerTag, _config.LauncherInstalledDarnerExe) = darner;
            (_config.ReVIctoryFolder, _config.ReVIctoryTag, _config.LauncherInstalledReVIctoryExe) = revi;
            throw;
        }
        if (!refresh) return;
        RefreshRunnerLocations();
    }

    private void RefreshRunnerLocations()
    {
        RefreshCnfPaths();
        UpdateCnfState();
        UpdateDarnerState();
        UpdateReVIctoryState();
        SyncPageRunnerStates();
        RefreshLocationBars();
        _ = CheckAllRunnersHealthAsync();
        _ = RefreshVersionAsync();
    }
}
