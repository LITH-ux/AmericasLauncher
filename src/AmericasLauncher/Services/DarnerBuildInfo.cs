// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Reads Darner's own build tag from its startup output and play logs (<c>darner-play-*.log</c>).
/// Logs are trusted only when the recorded executable size and SHA-256 match the current <c>darner.exe</c>.
/// </summary>
internal static partial class DarnerBuildInfo
{
    private const string LogPrefix = "darner-play-";
    private const int MaxLogsToScan = 24;
    private const int MaxHeaderLines = 64;
    private const int MaxHeaderBytes = 16 * 1024;

    internal sealed record LogHeader(string Tag, long Bytes, string Sha256);

    [GeneratedRegex(@"^\s*darner\s+build\s+(\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildLineRegex();

    [GeneratedRegex(@"^\s*exe\s+darner\.exe\s+(\d+)\s+bytes,\s+SHA-256\s+([0-9a-fA-F]{64})\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExeLineRegex();

    [GeneratedRegex(@"^v\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTagRegex();

    /// <summary>True when a build string looks like a release tag (ignores "dev" and arbitrary text).</summary>
    internal static bool IsReleaseTag(string? tag) =>
        !string.IsNullOrWhiteSpace(tag)
        && !string.Equals(tag, "dev", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(tag, "unknown", StringComparison.OrdinalIgnoreCase)
        && ReleaseTagRegex().IsMatch(tag);

    /// <summary>Parses a release build tag from Darner's startup header line (<c>darner build vYYYY.MM.DD.NN ...</c>).</summary>
    internal static string? TryParseBuildTag(string line)
    {
        var match = BuildLineRegex().Match(line);
        if (!match.Success) return null;
        var tag = match.Groups[1].Value.Trim();
        return IsReleaseTag(tag) ? tag : null;
    }

    /// <summary>Parses Darner's startup executable fingerprint line (<c>exe darner.exe N bytes, SHA-256 &lt;hex&gt;</c>).</summary>
    internal static bool TryParseExeLine(string line, out long bytes, out string sha256)
    {
        bytes = 0;
        sha256 = "";
        var match = ExeLineRegex().Match(line);
        if (!match.Success || !long.TryParse(match.Groups[1].Value, out bytes) || bytes <= 0) return false;
        sha256 = match.Groups[2].Value.ToLowerInvariant();
        return true;
    }

    /// <summary>Reads the build tag and executable fingerprint from the top of one <c>darner-play-*.log</c>.</summary>
    internal static LogHeader? TryReadHeader(string logPath)
    {
        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string? tag = null;
            long bytes = 0;
            string? sha256 = null;
            var totalBytes = 0;
            for (var i = 0; i < MaxHeaderLines && totalBytes < MaxHeaderBytes; i++)
            {
                var line = reader.ReadLine();
                if (line == null) break;
                totalBytes += line.Length + 2;
                tag ??= TryParseBuildTag(line);
                if (sha256 == null && TryParseExeLine(line, out var parsedBytes, out var parsedHash))
                {
                    bytes = parsedBytes;
                    sha256 = parsedHash;
                }
                if (tag != null && sha256 != null)
                    return new LogHeader(tag, bytes, sha256);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>Returns the folders where Darner writes <c>darner-play-*.log</c> (chosen home, default home, and beside the exe).</summary>
    internal static string[] LogDirectories(string darnerExe)
    {
        var dirs = new List<string>(3);
        var exeDir = Path.GetDirectoryName(darnerExe);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            var chosen = DarnerFolders.Read(exeDir).ChosenHome;
            if (!string.IsNullOrWhiteSpace(chosen)) dirs.Add(Path.Combine(chosen, "logs"));
        }
        dirs.Add(Path.Combine(DarnerFolders.DefaultHome, "logs"));
        if (!string.IsNullOrWhiteSpace(exeDir)) dirs.Add(Path.Combine(exeDir, "logs"));
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Returns the build tag recorded for <paramref name="darnerExe"/> in Darner's play logs,
    /// verified against both the file's byte length and SHA-256. Returns null if no matching log exists.
    /// </summary>
    internal static string? TryDetectFromLogs(string darnerExe, IEnumerable<string> logDirectories)
    {
        if (string.IsNullOrWhiteSpace(darnerExe)) return null;
        FileInfo exeInfo;
        try
        {
            exeInfo = new FileInfo(darnerExe);
            if (!exeInfo.Exists || exeInfo.Length <= 0) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        var exeLength = exeInfo.Length;
        var candidates = new List<FileInfo>();
        foreach (var dir in logDirectories)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles(LogPrefix + "*.log"))
                    candidates.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }

        var matchingSize = new List<LogHeader>();
        foreach (var log in candidates.OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxLogsToScan))
        {
            if (TryReadHeader(log.FullName) is { } header && header.Bytes == exeLength)
                matchingSize.Add(header);
        }
        if (matchingSize.Count == 0) return null;

        string actualHash;
        try
        {
            using var fs = new FileStream(darnerExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            actualHash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return matchingSize.FirstOrDefault(h => string.Equals(h.Sha256, actualHash, StringComparison.OrdinalIgnoreCase))?.Tag;
    }
}
