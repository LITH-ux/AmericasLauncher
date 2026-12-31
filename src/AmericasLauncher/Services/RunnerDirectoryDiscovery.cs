// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

// Candidates are shown for confirmation. Several runners share executable names.
internal sealed record RunnerLocationTarget(string Key, string Label, string Folder, string[] Markers,
    string? Repository = null, string? SingleFile = null, CnfRunner? Cnf = null, string? ReleaseRepository = null,
    bool SeparateMethodFolder = false);

internal static class RunnerDirectoryDiscovery
{
    internal static bool Matches(string folder, RunnerLocationTarget target)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            if (target.Key == RunnerIds.Suspect) return SuspectPackage.IsRecognizedRoot(folder);
            if (target.Cnf == CnfRunner.Gimzzy)
                return File.Exists(Path.Combine(folder, "bin", "launch.ps1")) && File.Exists(Path.Combine(folder, "play.cmd"))
                    && !InstallFinder.HasCnfScript(folder);
            if (target.Cnf is { } cnf && cnf != CnfRunner.Gimzzy)
            {
                if (!RunnerStorageResolver.CnfFilesPresentIn(folder) || !InstallFinder.HasCnfScript(folder)) return false;
                var owner = InstallFinder.CnfVariant(folder);
                return owner == RunnerRegistry.CnfId(cnf) || (owner == null && cnf == CnfRunner.Original);
            }
            if (target.ReleaseRepository is { Length: > 0 } releaseRepo)
            {
                var marker = Path.Combine(folder, ".al-release.txt");
                if (File.Exists(marker))
                {
                    var url = File.ReadLines(marker).FirstOrDefault(line => line.StartsWith("url=", StringComparison.OrdinalIgnoreCase));
                    if (url != null && !NormalizeRepo(url[4..]).Equals(NormalizeRepo(releaseRepo), StringComparison.OrdinalIgnoreCase)) return false;
                }
            }
            if (target.Repository is { Length: > 0 } expected && TryOrigin(folder, out var actual))
                return NormalizeRepo(actual).Equals(NormalizeRepo(expected), StringComparison.OrdinalIgnoreCase);
            foreach (var marker in target.Markers)
            {
                if (string.IsNullOrWhiteSpace(marker) || Path.IsPathRooted(marker)) continue;
                var path = Path.Combine(folder, marker);
                if (marker.Contains('*'))
                {
                    var parent = Path.GetDirectoryName(path);
                    if (parent != null && Directory.Exists(parent) &&
                        Directory.EnumerateFiles(parent, Path.GetFileName(path)).Any()) return true;
                }
                else if (File.Exists(path)) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return false;
    }

    private static bool TryOrigin(string folder, out string url)
    {
        url = "";
        var config = Path.Combine(folder, ".git", "config");
        if (!File.Exists(config) || new FileInfo(config).Length >= 65536) return false;
        var origin = false;
        foreach (var line in File.ReadLines(config))
        {
            var value = line.Trim();
            if (value.StartsWith('[')) origin = value.Equals("[remote \"origin\"]", StringComparison.OrdinalIgnoreCase);
            if (!origin || !value.StartsWith("url", StringComparison.OrdinalIgnoreCase)) continue;
            var i = value.IndexOf('=');
            if (i >= 0) { url = value[(i + 1)..].Trim(); return true; }
        }
        return false;
    }

    private static string NormalizeRepo(string url)
    {
        url = url.Trim().TrimEnd('/');
        if (url.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase)) url = "https://github.com/" + url[15..];
        return url.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? url[..^4] : url;
    }

    internal static IReadOnlyList<string> Roots(RunnerLocationTarget target)
    {
        var roots = new List<string> { target.Folder,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            RunnerService.EffectiveRunnersRoot };
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network)
                        roots.Add(drive.RootDirectory.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static void Search(RunnerLocationTarget target, IEnumerable<string> roots, Action<string> found, CancellationToken token)
    {
        InstallFinder.Walk(roots, folder =>
        {
            if (!Matches(folder, target)) return false;
            found(folder);
            return true;
        }, null, token, maxDepth: 6);
    }
}
