// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// WingVIn (git.gtahub.st/wingvindev/WingVIn): the Windows port of PengVIn (AMD GPUs).
/// Downloads WingVIn-windows-x64.zip from the Forgejo releases API and unpacks it into %LOCALAPPDATA%\wingvin.
/// Launch Game starts WingVIn.exe run --game &lt;gameDir&gt; directly without opening WingVIn's own launcher UI.
/// </summary>
public static class WingVInService
{
    public const string ReleasesApi = "https://git.gtahub.st/api/v1/repos/wingvindev/WingVIn/releases?limit=50";
    public const string ReleasesPage = "https://git.gtahub.st/wingvindev/WingVIn/releases";
    public const string GitUrl = "https://git.gtahub.st/wingvindev/WingVIn";
    private const string AssetName = "WingVIn-windows-x64.zip";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AmericasLauncher");
        return client;
    }

    public static string Dir => RunnerInstallPaths.ResolveDedicated(RunnerIds.WingVIn,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wingvin"));

    public static string ExePath => Path.Combine(Dir, "WingVIn.exe");

    /// <summary>Portable saves folder (paths::data_home().join("saves")).</summary>
    public static string SavesDir => Path.Combine(Dir, "saves");

    /// <summary>Portable mods folder (paths::mods() = data_home().join("mods")).</summary>
    public static string ModsDir => Path.Combine(Dir, "mods");

    /// <summary>Portable shader/runtime cache folder (paths::cache_home()).</summary>
    public static string CacheDir => Path.Combine(Dir, "cache");

    /// <summary>WingVIn's portable configuration file beside WingVIn.exe.</summary>
    public static string ConfigPath => Path.Combine(Dir, "config.toml");

    private static string StatePath => Path.Combine(Dir, "wingvin.json");

    public static bool IsInstalled => File.Exists(ExePath);

    public sealed record Release(string Tag, bool PreRelease, string AssetUrl);

    public sealed class State
    {
        public string? Tag { get; set; }
        /// <summary>"stable": Install Stable, checks stable releases only. "select": a version picked in Select Version.</summary>
        public string Channel { get; set; } = "stable";
    }

    public static State LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new State();
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new State();
    }

    public static void SaveState(State state)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(state));
    }

    /// <summary>
    /// Writes or updates the top-level <c>game = "..."</c> entry in <c>config.toml</c>,
    /// preserving every other setting and section.
    /// </summary>
    public static void WriteGameDir(string gameFolder)
    {
        if (string.IsNullOrWhiteSpace(gameFolder)) return;
        Directory.CreateDirectory(Dir);
        var escaped = gameFolder.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var entry = $"game = \"{escaped}\"";
        var lines = File.Exists(ConfigPath) ? File.ReadAllLines(ConfigPath).ToList() : new List<string>();
        var firstSection = lines.FindIndex(l => l.TrimStart().StartsWith('['));
        var searchEnd = firstSection < 0 ? lines.Count : firstSection;
        var rx = new Regex(@"^\s*game\s*=", RegexOptions.CultureInvariant);
        var existing = lines.FindIndex(0, searchEnd, l => rx.IsMatch(l));
        if (existing >= 0) lines[existing] = entry;
        else lines.Insert(0, entry);
        File.WriteAllLines(ConfigPath, lines, new UTF8Encoding(false));
    }

    /// <summary>Reads key/value entries from <c>config.toml</c>, keyed by (section, key) in lowercase.</summary>
    public static Dictionary<(string Section, string Key), string> ReadConfig()
    {
        var result = new Dictionary<(string, string), string>();
        if (!File.Exists(ConfigPath)) return result;
        var section = "";
        var headerRx = new Regex(@"^\s*\[([^\]]+)\]\s*$", RegexOptions.CultureInvariant);
        var kvRx = new Regex(@"^\s*([A-Za-z0-9_.-]+)\s*=\s*(.+?)\s*$", RegexOptions.CultureInvariant);
        foreach (var raw in File.ReadAllLines(ConfigPath))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            if (headerRx.Match(raw) is { Success: true } h)
            {
                section = h.Groups[1].Value.Trim().ToLowerInvariant();
                continue;
            }
            if (kvRx.Match(raw) is { Success: true } kv)
            {
                var value = StripTomlComment(kv.Groups[2].Value).Trim();
                if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                    value = value[1..^1].Replace("\\\\", "\\").Replace("\\\"", "\"");
                result[(section, kv.Groups[1].Value.Trim().ToLowerInvariant())] = value;
            }
        }
        return result;
    }

    private static string StripTomlComment(string raw)
    {
        var inQuotes = false;
        var escape = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (escape) { escape = false; continue; }
            if (inQuotes && c == '\\') { escape = true; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (!inQuotes && c == '#') return raw[..i];
        }
        return raw;
    }

    /// <summary>Updates or inserts typed TOML values inside their sections in <c>config.toml</c>, preserving other lines.</summary>
    public static void WriteConfig(IEnumerable<(string Section, string Key, string RawTomlValue)> updates)
    {
        Directory.CreateDirectory(Dir);
        var lines = File.Exists(ConfigPath) ? File.ReadAllLines(ConfigPath).ToList() : new List<string>();
        foreach (var (section, key, rawValue) in updates)
        {
            var header = "[" + section + "]";
            var lineText = $"{key} = {rawValue}";
            var keyRx = new Regex(@"^\s*" + Regex.Escape(key) + @"\s*=", RegexOptions.CultureInvariant);

            var secIdx = lines.FindIndex(l => string.Equals(l.Trim(), header, StringComparison.OrdinalIgnoreCase));
            if (secIdx >= 0)
            {
                var nextSec = lines.FindIndex(secIdx + 1, l => l.TrimStart().StartsWith('['));
                var end = nextSec < 0 ? lines.Count : nextSec;
                var found = lines.FindIndex(secIdx + 1, end - (secIdx + 1), l => keyRx.IsMatch(l));
                if (found >= 0) lines[found] = lineText;
                else lines.Insert(end, lineText);
            }
            else
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add(header);
                lines.Add(lineText);
            }
        }
        File.WriteAllLines(ConfigPath, lines, new UTF8Encoding(false));
    }

    /// <summary>Lists non-draft releases that ship WingVIn-windows-x64.zip.</summary>
    public static async Task<List<Release>> GetReleasesAsync()
    {
        using var response = await Http.GetAsync(ReleasesApi);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var list = new List<Release>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var pre = r.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            string? url = null;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                    url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
            if (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(url))
                list.Add(new Release(tag, pre, url));
        }
        return list;
    }

    public static Release? LatestStable(List<Release> releases) =>
        releases.FirstOrDefault(r => !r.PreRelease);

    public static Release? FindUpdate(List<Release> releases, string installedTag, string channel)
    {
        var candidate = channel == "select" ? releases.FirstOrDefault() : LatestStable(releases);
        if (candidate == null) return null;
        if (string.IsNullOrWhiteSpace(installedTag)) return candidate;
        return string.Equals(candidate.Tag, installedTag, StringComparison.OrdinalIgnoreCase) ? null : candidate;
    }

    /// <summary>Downloads WingVIn-windows-x64.zip and unpacks it into %LOCALAPPDATA%\wingvin.</summary>
    public static async Task InstallAsync(Release release, Action<string> status)
    {
        if (string.IsNullOrEmpty(release.AssetUrl))
            throw new IOException($"WingVIn {release.Tag} has no {AssetName}.");

        Directory.CreateDirectory(Dir);
        var zipPath = Path.Combine(Path.GetTempPath(), $"wingvin-{Guid.NewGuid():N}.zip");
        var staging = Path.Combine(Path.GetTempPath(), $"wingvin-extract-{Guid.NewGuid():N}");
        try
        {
            status($"Downloading WingVIn {release.Tag} ({AssetName})...");
            using (var response = await Http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1;
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = File.Create(zipPath);
                var buffer = new byte[1024 * 64];
                long readTotal = 0;
                int lastPercent = -1;
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read));
                    readTotal += read;
                    if (total > 0)
                    {
                        var percent = (int)(readTotal * 100 / total);
                        if (percent >= lastPercent + 10 || percent == 100)
                        {
                            lastPercent = percent;
                            status($"Downloading WingVIn {release.Tag}... {percent}%");
                        }
                    }
                }
            }

            status($"Extracting WingVIn {release.Tag}...");
            Directory.CreateDirectory(staging);
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var fullStaging = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    if (!dest.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("WingVIn archive contains an unsafe path: " + entry.FullName);
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }

            // If the zip wrapped everything inside one top-level folder, use that folder as the root.
            var sourceRoot = staging;
            if (!File.Exists(Path.Combine(sourceRoot, "WingVIn.exe")))
            {
                var dirs = Directory.GetDirectories(staging);
                if (dirs.Length == 1 && File.Exists(Path.Combine(dirs[0], "WingVIn.exe")))
                    sourceRoot = dirs[0];
            }

            if (!File.Exists(Path.Combine(sourceRoot, "WingVIn.exe")))
                throw new IOException($"{AssetName} did not contain WingVIn.exe.");

            CopyDirectory(sourceRoot, Dir);

            var state = LoadState();
            state.Tag = release.Tag;
            SaveState(state);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            var dest = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
        }
        foreach (var sub in Directory.GetDirectories(source))
        {
            var dest = Path.Combine(target, Path.GetFileName(sub));
            CopyDirectory(sub, dest);
        }
    }
}
