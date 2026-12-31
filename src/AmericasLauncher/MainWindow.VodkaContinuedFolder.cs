// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>Manage > Move Runner folder for Vodka Continued and Larp More Better: the build, data, cache, mods and runtime files move together.</summary>
public partial class MainWindow
{
    private void MoveVodkaContinuedFolder()
    {
        if (!CanChangeVodkaFolder() || _launchCts != null) return;
        MoveOwnRunnerFolder("Vodka Continued", "vodka-continued", RunnerService.VodkaContinuedRoot, UseVodkaContinuedFolder);
    }

    private void MoveLmbFolder()
    {
        if (!CanChangeVodkaFolder() || _launchCts != null || _lmbPanel?.IsBusy == true) return;
        MoveOwnRunnerFolder(BuiltInRunners.Lmb.Title, "larp-more-better", LmbService.Root, UseLmbFolder);
    }

    private void MoveTequilaFolder()
    {
        if (!CanChangeVodkaFolder() || _launchCts != null || _tqRunning || _tqBusy) return;
        MoveOwnRunnerFolder(BuiltInRunners.Tequila.Title, "tequila-n", TequilaService.Dir, UseTequilaFolder);
    }

    /// <summary>Moves a runner's whole folder into a new location, then lets <paramref name="use"/> point the launcher at it.</summary>
    private async void MoveOwnRunnerFolder(string title, string leaf, string source, Action<string, string> use)
    {
        if (!Directory.Exists(source))
        {
            LocBox.Show(title + " is not installed in " + source + ".", title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var picked = PickFolder("Choose the new location for the " + title + " folder", Path.GetDirectoryName(source) ?? source);
        if (picked == null || !CanChangeVodkaFolder()) return;
        picked = Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked));
        // The runner always gets a folder of its own: uninstalling deletes it, so it must not hold other files.
        var target = Path.GetFileName(picked).Equals(leaf, StringComparison.OrdinalIgnoreCase)
            ? picked : Path.Combine(picked, leaf);
        if (target.Equals(source, StringComparison.OrdinalIgnoreCase)) return;

        var (win, progress) = CreateMoveProgressDialog("Move " + title + " folder", "Moving " + title + ": {0}% ({1} of {2})");
        _vodkaMoving = true;
        var finished = false;
        win.Closing += (_, e) => { if (!finished) e.Cancel = true; };
        string? leftover = null;
        async Task MoveAsync()
        {
            await Task.Yield();
            try
            {
                // Always a copy, also on the same drive: the original is deleted only after everything has arrived
                // and the new location is saved.
                await Task.Run(() => FolderTransfer.CopyThenRemove(source, target, progress, FolderTransfer.Measure(source),
                    allowEmpty: true, commit: () => Dispatcher.Invoke(() => use(source, target))));
            }
            catch (FolderTransfer.LeftoverException ex) { leftover = ex.Message; }   // the new folder is complete
            finally
            {
                finished = true;
                win.Close();
            }
        }

        try
        {
            using var lease = _sharedSaves.BeginPrivateMutation();
            var work = MoveAsync();
            win.ShowDialog();
            await work;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not move the " + title + " folder. Nothing was changed; your files are still in " + source + ".\n\n" + ex.Message,
                title, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            _vodkaMoving = false;
            RefreshVodkaFolders();
            RefreshLocationBars();
            RefreshRunnersPage();
        }

        LocBox.Show("The " + title + " folder was moved to: " + target + (leftover == null ? "" : "\n\n" + leftover),
            title, MessageBoxButton.OK, leftover == null ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    // The data, cache, mods, native and VISE variables follow the new folder, and any paths the player typed are rewritten.
    private void UseVodkaContinuedFolder(string source, string target)
    {
        var standard = target.Equals(RunnerService.DefaultVodkaContinuedRoot, StringComparison.OrdinalIgnoreCase);

        // Rewrite any old absolute path stored inside Vodka Continued's or VISE's own config/INI files.
        foreach (var rel in new[] { "vise.ini", "bindings.ini", "config.toml", "launcher.json", Path.Combine("data", "7952987A", "settings.ini") })
        {
            var cfgFile = Path.Combine(target, rel);
            if (!File.Exists(cfgFile)) continue;
            try
            {
                var text = File.ReadAllText(cfgFile);
                var moved = FolderRelocation.RewriteAll(text, source, target);
                if (moved != text) File.WriteAllText(cfgFile, moved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        var previous = _config.VodkaContinuedDir;
        _config.VodkaContinuedDir = RunnerService.VodkaContinuedDir = standard ? "" : target;
        try { _configService.SaveOrThrow(_config); }
        catch
        {
            _config.VodkaContinuedDir = RunnerService.VodkaContinuedDir = previous;
            throw;
        }
        RelocateLaunchOptions(RunnerIds.VodkaContinued, source, target, @"%LOCALAPPDATA%\vodka-continued");

        // Ensure core path env vars (cache, data, mods, native root, and VISE) explicitly follow the moved folder
        // without overriding Shared Saves if LARP_DATA_DIR points elsewhere.
        var existing = _launchStore.Get(RunnerIds.VodkaContinued) ?? new RunnerLaunchOptions();
        var env = new Dictionary<string, string>(existing.Env, StringComparer.OrdinalIgnoreCase);
        var hasVise = File.Exists(Path.Combine(target, "vise_core.dll"));
        var sourceData = Path.Combine(source, "data");
        if (!standard)
        {
            env["LARP_CACHE_DIR"] = Path.Combine(target, "cache");
            env["LARP_MODS_DIR"] = Path.Combine(target, "mods");
            env["VODKA_NATIVE_ROOT"] = Path.Combine(target, "cache", "native");
            if (!env.TryGetValue("LARP_DATA_DIR", out var curData)
                || string.IsNullOrWhiteSpace(curData)
                || curData.StartsWith(sourceData, StringComparison.OrdinalIgnoreCase))
            {
                env["LARP_DATA_DIR"] = Path.Combine(target, "data");
            }
            if (hasVise)
            {
                env["VISE_HOME"] = target;
                env["VISE_MODS_DIR"] = Path.Combine(target, "mods");
                env["VISE_PLUGINS_DIR"] = Path.Combine(target, "plugins");
            }
        }
        else
        {
            // Back at the default folder: remove auto-pinned custom paths that pointed to the old moved folder.
            foreach (var key in new[] { "LARP_CACHE_DIR", "LARP_MODS_DIR", "VODKA_NATIVE_ROOT", "VISE_HOME", "VISE_MODS_DIR", "VISE_PLUGINS_DIR" })
            {
                if (env.TryGetValue(key, out var val) && val.StartsWith(target, StringComparison.OrdinalIgnoreCase))
                    env.Remove(key);
            }
        }
        _launchStore.Set(RunnerIds.VodkaContinued, new RunnerLaunchOptions
        {
            Env = env,
            ExtraArgs = existing.ExtraArgs,
        });
        if (_launchStore.Save() is { } problem) _runnerLogs.Get(RunnerIds.VodkaContinued).Write("[!!] " + problem);
        LoadLaunchOptionsEditor();
    }

    private void UseLmbFolder(string source, string target)
    {
        var standard = target.Equals(LmbService.DefaultRoot, StringComparison.OrdinalIgnoreCase);
        // LMB's own settings file can name folders too, with either slash or a doubled backslash.
        var toml = Path.Combine(target, "lmb.toml");
        if (File.Exists(toml))
        {
            var text = File.ReadAllText(toml);
            var moved = FolderRelocation.RewriteAll(text, source, target);
            if (moved != text) File.WriteAllText(toml, moved);
        }
        var previous = _config.LmbDir;
        _config.LmbDir = LmbService.MovedDir = standard ? "" : target;
        try { _configService.SaveOrThrow(_config); }
        catch
        {
            _config.LmbDir = LmbService.MovedDir = previous;
            throw;
        }
        RelocateLaunchOptions(RunnerIds.Lmb, source, target, @"%LOCALAPPDATA%\larp-more-better");
        _lmbPanel?.Refresh();
    }

    private void UseTequilaFolder(string source, string target)
    {
        var defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "tequila-n");
        var standard = target.Equals(defaultDir, StringComparison.OrdinalIgnoreCase);

        // Rewrite any old absolute path stored inside Tequila's own config/INI files.
        foreach (var rel in new[] { "tequila.json", "bindings.ini", Path.Combine("data", "7952987A", "settings.ini") })
        {
            var cfgFile = Path.Combine(target, rel);
            if (!File.Exists(cfgFile)) continue;
            try
            {
                var text = File.ReadAllText(cfgFile);
                var moved = FolderRelocation.RewriteAll(text, source, target);
                if (moved != text) File.WriteAllText(cfgFile, moved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // Persist the new Tequila root (rolls back cleanly if saving config fails).
        var hadPrev = _config.RunnerInstallFolders.TryGetValue(RunnerIds.Tequila, out var previous);
        if (standard) _config.RunnerInstallFolders.Remove(RunnerIds.Tequila);
        else _config.RunnerInstallFolders[RunnerIds.Tequila] = target;
        try
        {
            _configService.SaveOrThrow(_config);
            RunnerInstallPaths.Configure(_config.RunnerInstallFolders);
        }
        catch
        {
            if (hadPrev && previous != null) _config.RunnerInstallFolders[RunnerIds.Tequila] = previous;
            else _config.RunnerInstallFolders.Remove(RunnerIds.Tequila);
            RunnerInstallPaths.Configure(_config.RunnerInstallFolders);
            throw;
        }

        // Rewrite all DLSS/FSR/XeSS/Streamline/Data/Cache/Mods/Bindings/MFG paths in launch options.
        RelocateLaunchOptions(RunnerIds.Tequila, source, target, @"%LOCALAPPDATA%\tequila-n");
        TequilaLog($"Moved Tequila folder from {source} to {target}. Updated data, cache, mods, and runtime paths.");
    }

    private void RelocateLaunchOptions(string runnerId, string source, string target, string? variableForm)
    {
        if (_launchStore.Get(runnerId) is not { } options) return;
        string Moved(string value)
        {
            value = FolderRelocation.RewriteAll(value, source, target);
            return variableForm == null ? value : FolderRelocation.Rewrite(value, variableForm, target);
        }
        _launchStore.Set(runnerId, new RunnerLaunchOptions
        {
            Env = options.Env.ToDictionary(pair => pair.Key, pair => Moved(pair.Value), StringComparer.OrdinalIgnoreCase),
            ExtraArgs = Moved(options.ExtraArgs)
        });
        if (_launchStore.Save() is { } problem) _runnerLogs.Get(runnerId).Write("[!!] " + problem);
        LoadLaunchOptionsEditor();
    }
}
