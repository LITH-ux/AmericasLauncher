// SPDX-License-Identifier: GPL-2.0-only
using System.IO.Compression;
using AmericasLauncher.Services;

if (args is ["--vodka-writer", var rootPath, var archivePath, var stopPoint])
{
    VodkaSwapChecks.RunChild(rootPath, archivePath, stopPoint);
    return;
}
var temp = Directory.CreateTempSubdirectory("al-release-").FullName;
try
{
    var root = Path.Combine(temp, "custom1");
    var zip = Path.Combine(temp, "release.zip");
    using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(archive.CreateEntry("game-v2.exe").Open());
        writer.Write("new");
    }
    Directory.CreateDirectory(Path.Combine(root, "data"));
    var save = Path.Combine(root, "data", "slot.sav");
    File.WriteAllText(save, "player");
    File.WriteAllText(Path.Combine(root, "game-v1.exe"), "old");

    void Install() => ReleaseDownload.UnpackInto(zip, root, _ => true, "empty",
        name => !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    // A file held open stops the folder swap. Nothing of the player's may be lost.
    using (File.Open(Path.Combine(root, "game-v1.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
    {
        try
        {
            Install();
            throw new Exception("Expected the locked folder to stop the install.");
        }
        catch (IOException) { }
    }
    Check(File.ReadAllText(save) == "player", "the save survives a failed install");
    Check(File.Exists(Path.Combine(root, "game-v1.exe")) && !File.Exists(Path.Combine(root, "game-v2.exe")),
        "the old release is left as it was");
    Check(Directory.GetDirectories(temp).Length == 1, "no staging folder is left");

    Install();
    Check(File.ReadAllText(save) == "player", "the save is carried over");
    Check(File.Exists(Path.Combine(root, "game-v2.exe")), "the new program is there");
    Check(!File.Exists(Path.Combine(root, "game-v1.exe")), "the old program is not carried over");

    // Issue #1352: overlapping top-level folders (like scripts\ or mods\) must merge recursively
    // instead of wiping the player's existing files and subfolders.
    var overlapZip = Path.Combine(temp, "overlap.zip");
    using (var archive = ZipFile.Open(overlapZip, ZipArchiveMode.Create))
    {
        using (var w = new StreamWriter(archive.CreateEntry("game-v3.exe").Open())) w.Write("v3");
        using (var w = new StreamWriter(archive.CreateEntry("scripts/get-runtimes.ps1").Open())) w.Write("runtime");
        using (var w = new StreamWriter(archive.CreateEntry("mods/readme.txt").Open())) w.Write("readme");
    }
    Directory.CreateDirectory(Path.Combine(root, "scripts", "leonida_patrol", "saves"));
    File.WriteAllText(Path.Combine(root, "scripts", "leonida_patrol.luau"), "mod-script");
    File.WriteAllText(Path.Combine(root, "scripts", "leonida_patrol", "saves", "officer.json"), "mod-save");
    Directory.CreateDirectory(Path.Combine(root, "mods"));
    File.WriteAllText(Path.Combine(root, "mods", "my_mod.dll"), "mod-dll");

    void InstallOverlap() => ReleaseDownload.UnpackInto(overlapZip, root, _ => true, "empty",
        name => !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    // Rollback must also restore nested carried files when the swap fails.
    using (File.Open(Path.Combine(root, "game-v2.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
    {
        try
        {
            InstallOverlap();
            throw new Exception("Expected locked folder to stop overlapping install.");
        }
        catch (IOException) { }
    }
    Check(File.ReadAllText(Path.Combine(root, "scripts", "leonida_patrol.luau")) == "mod-script", "rollback kept nested script");
    Check(File.ReadAllText(Path.Combine(root, "scripts", "leonida_patrol", "saves", "officer.json")) == "mod-save", "rollback kept nested mod save");
    Check(File.ReadAllText(Path.Combine(root, "mods", "my_mod.dll")) == "mod-dll", "rollback kept mods file");

    InstallOverlap();
    Check(File.Exists(Path.Combine(root, "game-v3.exe")), "v3 program installed");
    Check(File.ReadAllText(Path.Combine(root, "scripts", "get-runtimes.ps1")) == "runtime", "new scripts file installed");
    Check(File.ReadAllText(Path.Combine(root, "scripts", "leonida_patrol.luau")) == "mod-script", "existing script preserved");
    Check(File.ReadAllText(Path.Combine(root, "scripts", "leonida_patrol", "saves", "officer.json")) == "mod-save", "existing mod save preserved");
    Check(File.ReadAllText(Path.Combine(root, "mods", "readme.txt")) == "readme", "new mods file installed");
    Check(File.ReadAllText(Path.Combine(root, "mods", "my_mod.dll")) == "mod-dll", "existing mods file preserved");
    Check(File.ReadAllText(save) == "player", "existing save preserved across overlapping update");

    Console.WriteLine("Release unpack checks passed.");
    VodkaSwapChecks.Run(Directory.CreateDirectory(Path.Combine(temp, "vodka-fixtures")).FullName);
}
finally { Directory.Delete(temp, recursive: true); }

static void Check(bool ok, string what)
{
    if (!ok) throw new Exception("FAILED: " + what);
}
