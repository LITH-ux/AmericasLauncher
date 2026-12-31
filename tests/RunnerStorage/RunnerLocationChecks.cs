// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using static StorageFixture;

internal static class RunnerLocationChecks
{
    internal static void Run()
    {
        RunnerLocationSelectionChecks.Run();
        var searching = RunnerLocationSearchText.For("Suspect", 0, searching: true);
        var empty = RunnerLocationSearchText.For("Suspect", 0, searching: false);
        var matched = RunnerLocationSearchText.For("Suspect", 2, searching: false);
        Check(searching.Heading == null && searching.Status == "Searching for Suspect folders on this PC…",
            "searching does not claim folders were found");
        Check(empty.Heading == null && empty.Status == "No Suspect folders were found. Enter a path above or select Browse.",
            "empty search shows only the selected runner's empty state");
        Check(matched.Heading == "Folders found for Suspect" && matched.Status == "Select a folder for Suspect, or enter a path above.",
            "matching folders show a heading and selection guidance");
        using var f = new StorageFixture();
        var root = f.Config.CustomRunnersDir;
        Check(BogdyPackage.Root == Path.Combine(root, "victory-bogdy") &&
            BogdyPackage.NvidiaRoot == Path.Combine(root, "victory-bogdy-nvidia"), "Bogdy packages respect the shared default");
        Check(SuspectPackage.Root == Path.Combine(root, "Suspect") &&
            CoroqService.Dir == Path.Combine(root, "coroq"), "dedicated packages respect the shared default");
        Check(f.Paths.CnfFolder(CnfRunner.Community) == Path.Combine(root, "CNF-Larp-Community") &&
            f.Paths.FoxHoundRoot == Path.Combine(root, "foxhound"), "CNF and FoxHound respect the shared default");
        f.Custom.Exe = @"target\release\victory.exe";
        var source = f.At("G", "custom-source");
        var release = f.At("G", "custom-release");
        var old = RunnerService.SourceDir(f.Custom);
        f.Storage.SetInstallFolder(RunnerInstallPaths.SourceKey(f.Custom.Id), source);
        f.Storage.SetInstallFolder(RunnerInstallPaths.ReleaseKey(f.Custom.Id), release);
        Check(RunnerService.SourceDir(f.Custom) == source && RunnerService.ReleaseDir(f.Custom) == release
            && old != source, "independent source and release locations");
        Check(RunnerService.SourceDir(f.Vodka) != source, "one runner does not change another");
        f.Put(Path.Combine(release, "victory.exe"));
        Check(RunnerService.GetActiveRelease(f.Custom) is { Tag: "" }, "manual release works without a fabricated version");
        f.Storage.SetInstallFolder(RunnerIds.Bogdy, f.At("G", "bogdy-amd"));
        f.Storage.SetInstallFolder(RunnerInstallPaths.BogdyNvidiaKey, f.At("G", "bogdy-nvidia"));
        Check(BogdyPackage.Root == f.At("G", "bogdy-amd") && BogdyPackage.NvidiaRoot == f.At("G", "bogdy-nvidia"),
            "independent Bogdy GPU packages");
        f.Storage.SetInstallFolder(RunnerIds.CnfCommunity, f.At("G", "cnf"));
        Check(f.Paths.CnfFolder(CnfRunner.Community) == f.At("G", "cnf"), "CNF uses its own override");
        f.Storage.SetInstallFolder(RunnerIds.Darner, f.At("G", "game"));
        Check(f.Paths.Executable(RunnerIds.Darner) == f.At("G", "game", "darner.exe"), "single-file runner uses selected folder");
        f.Storage.SetInstallFolder(RunnerIds.Darner, null);
        Check(f.Paths.Executable(RunnerIds.Darner) == Path.Combine(root, "darner", "darner.exe"),
            "removing an override restores the shared runner folder");
        f.Config.DarnerFolder = f.Config.GameFolder;
        var oldDarner = f.Put(Path.Combine(f.Config.GameFolder, "darner.exe"));
        Check(f.Paths.Executable(RunnerIds.Darner) == oldDarner, "an existing legacy single-file installation remains active");
        Check(!RunnerInstallPaths.IsValid(Path.GetPathRoot(source)) && !RunnerInstallPaths.IsValid("relative"),
            "drive roots and relative paths rejected");

        var releaseTarget = new RunnerLocationTarget("test:release", "Release", release, ["victory.exe"],
            ReleaseRepository: "https://github.com/example/runner");
        var releaseMarker = f.Put(Path.Combine(release, ".al-release.txt"), "url=https://github.com/other/runner\n");
        Check(!RunnerDirectoryDiscovery.Matches(release, releaseTarget) && RunnerService.GetActiveRelease(f.Custom) == null,
            "a release recorded for another repository is not adopted");
        File.Delete(releaseMarker);

        var target = new RunnerLocationTarget("test", "Test", source, [@"target\release\victory.exe"],
            "https://github.com/example/runner.git");
        f.Put(Path.Combine(source, "target", "release", "victory.exe"));
        var config = f.Put(Path.Combine(source, ".git", "config"), "[remote \"origin\"]\n url = https://github.com/other/runner.git\n");
        Check(!RunnerDirectoryDiscovery.Matches(source, target), "a different origin rejects a matching executable");
        File.WriteAllText(config, "[remote \"origin\"]\n url = git@github.com:example/runner.git\n");
        Check(RunnerDirectoryDiscovery.Matches(source, target), "SSH origin matches HTTPS repository");
        var found = new List<string>();
        RunnerDirectoryDiscovery.Search(target, [f.At("G")], found.Add, CancellationToken.None);
        Check(found.SequenceEqual([source]), "search returns the installation root");
        found.Clear();
        RunnerDirectoryDiscovery.Search(target, [f.At("G")], found.Add, new CancellationToken(true));
        Check(found.Count == 0, "cancelled search does no work");

        var suspect = f.At("G", "suspect-home");
        var native = Path.Combine(suspect, "native");
        var exe = f.Put(Path.Combine(native, "suspect-native.exe"), "old executable");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(exe))).ToLowerInvariant();
        f.Put(Path.Combine(native, "suspect-native.json"), JsonSerializer.Serialize(new { version = "v3.0.1", exe_sha256 = hash }));
        var maker = f.Put(Path.Combine(native, "native", "suspect-native-maker.exe"), "maker");
        var mod = f.Put(Path.Combine(suspect, "mods", "keep.ini"), "user data");
        var suspectTarget = new RunnerLocationTarget(RunnerIds.Suspect, "Suspect", suspect, []);
        Check(RunnerDirectoryDiscovery.Matches(suspect, suspectTarget) && !RunnerDirectoryDiscovery.Matches(native, suspectTarget),
            "Suspect discovers the real root without treating the maker as a release");
        RunnerInstallPaths.Configure(new Dictionary<string, string> { [RunnerIds.Suspect] = suspect });
        Check(SuspectPackage.LoadState() is { Native: true, NativeTag: "v3.0.1" } && SuspectPackage.ExePathFor(true) == exe,
            "external Suspect Native retains its version and executable");
        var download = f.Put(f.At("G", "suspect-download.exe"), "new executable");
        SuspectPackage.InstallExternalNative(download, suspect, "v3.2.0");
        Check(File.ReadAllText(exe) == "new executable" && SuspectPackage.LoadState().NativeTag == "v3.2.0"
            && File.ReadAllText(maker) == "maker" && File.ReadAllText(mod) == "user data", "external Native update preserves prepared files and mods");
        File.WriteAllText(exe, "modified executable");
        var refused = false;
        try { SuspectPackage.InstallExternalNative(download, suspect, "v3.2.0"); } catch (IOException) { refused = true; }
        Check(refused && File.ReadAllText(exe) == "modified executable", "external Native refuses a checksum mismatch");
        RunnerInstallPaths.Configure(null);
        ClassicDataFolder();
    }

    // The engine picks its data folder itself. A launcher that looks elsewhere shows no saves and restores to a folder
    // the game never reads.
    private static void ClassicDataFolder()
    {
        using var f = new StorageFixture();
        var exeDir = f.At("G", "Suspect", "classic");
        var local = f.At("L");
        var set = new Dictionary<string, string>();
        string Data() => SuspectPackage.ClassicDataDir(name => set.GetValueOrDefault(name), exeDir, local);

        f.Put(Path.Combine(local, "suspect-classic", "data", "7952987A", "saves", "save"));
        Check(Data() == Path.Combine(local, "Suspect", "data"),
            "Suspect Classic data is in its home, not beside a moved engine or in suspect-classic");

        var old = Path.Combine(local, "VIctorySuspect");
        f.Put(Path.Combine(old, "data", "7952987A", "saves", "save"));
        Check(Data() == Path.Combine(old, "data"), "the home from before 3.0 is used until it is renamed");
        f.Put(Path.Combine(local, "Suspect", "data", "7952987A", "saves", "save"));
        f.Put(Path.Combine(local, "Suspect", "launcher", "home.lock"));
        Check(Data() == Path.Combine(local, "Suspect", "data"), "a home that Suspect's launcher took wins over the earlier one");

        set["VICTORY_SUSPECT_HOME"] = f.At("old-home");
        Check(Data() == f.At("old-home", "data"), "the earlier home variable still works");
        set["SUSPECT_HOME"] = f.At("home");
        Check(Data() == f.At("home", "data"), "SUSPECT_HOME wins over the earlier variable");
        Directory.CreateDirectory(Path.Combine(exeDir, "data"));
        Check(Data() == Path.Combine(exeDir, "data"), "a data folder beside the engine wins over the home");
        set["SUSPECT_DATA_DIR"] = f.At("chosen");
        Check(Data() == f.At("chosen"), "SUSPECT_DATA_DIR wins over every other folder");
        set["SUSPECT_DATA_DIR"] = "";
        Check(Data() == Path.Combine(exeDir, "data"), "an empty variable counts as not set");
    }
}
