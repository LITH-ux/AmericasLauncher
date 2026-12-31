// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// The AMD card installs the newest compatible VIctory - Bogdy package. Its zip parts are joined, unpacked into
/// %LOCALAPPDATA%\VIctoryBogdy and played with that folder's PLAY.cmd. Nothing is built.
/// The Nvidia choice installs the "-nvidia" releases into %LOCALAPPDATA%\victory-bogdy-n and plays with bogdy-cli.exe.
/// </summary>
internal static class BogdyPackage
{
    public const string ApiUrl = "https://victorybogdy.xyz/git/api/v1/repos/victory-bogdy/victory-bogdy/releases?limit=50";
    public const string Exe = "victory-amd.exe";
    public const string Play = "PLAY.cmd";
    public const string GameFolderFile = "game-folder.txt";
    public const string VersionFile = "installed-version.txt";

    /// <summary>The installed package's folder: the only thing that stays after an install.</summary>
    public static string Root => RunnerInstallPaths.ResolveDedicated(Models.RunnerIds.Bogdy,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VIctoryBogdy"));

    public static string ExePath => Path.Combine(Root, Exe);

    public const string NvidiaExe = "bogdy-cli.exe";
    public const string NvidiaNewExe = "victory-nvidia.exe";
    public static string NvidiaRoot => RunnerInstallPaths.ResolveDedicated(RunnerInstallPaths.BogdyNvidiaKey,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory-bogdy-n"));
    public static string RootFor(bool nvidia) => nvidia ? NvidiaRoot : Root;
    public static string ExeFor(bool nvidia) => nvidia ? NvidiaExe : Exe;
    public static string ExePathFor(bool nvidia)
    {
        var root = RootFor(nvidia);
        if (nvidia)
        {
            var next = Path.Combine(root, NvidiaNewExe);
            if (File.Exists(next)) return next;
        }
        return Path.Combine(root, ExeFor(nvidia));
    }

    /// <summary>
    /// Since V3.2 DELUXE the package's program only prepares the game. It makes the game's own program in this folder
    /// (also called victory-amd.exe), starts it and exits, so the game runs on with no living parent.
    /// </summary>
    public static string NativeFolderFor(bool nvidia) => Path.Combine(RootFor(nvidia), "native");

    /// <summary>The DELUXE (V3.2 DELUXE, V3.3+) folder holding its own data, cache and logs.</summary>
    public static string DeluxeRoot => Path.Combine(Root, "deluxe");
    public static string DeluxeDataRoot => Path.Combine(DeluxeRoot, "data");
    public static string DeluxeCacheRoot => Path.Combine(DeluxeRoot, "cache");
    public static string DeluxeLogsDir => Path.Combine(DeluxeRoot, "logs");

    /// <summary>The NVIDIA native engine (v1.1.0-nvidia+) keeps its own data, cache and logs under VIctoryBogdy-NVIDIA\nativa.</summary>
    public static string NvidiaNativeHome => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VIctoryBogdy-NVIDIA", "nativa");
    public static string NvidiaNativeDataRoot => Path.Combine(NvidiaNativeHome, "data");
    public static string NvidiaNativeCacheRoot => Path.Combine(NvidiaNativeHome, "cache");
    public static string NvidiaNativeLogsDir => Path.Combine(NvidiaNativeHome, "logs");

    /// <summary>True when the installed NVIDIA package is the native v1.1+ engine (nativa.json / PLAY_NVIDIA.ps1 / victory-nvidia.exe without bogdy-cli.exe).</summary>
    public static bool IsNvidiaNative(string? root = null)
    {
        var dir = root ?? NvidiaRoot;
        return File.Exists(Path.Combine(dir, "nativa.json"))
            || File.Exists(Path.Combine(dir, "scripts", "PLAY_NVIDIA.ps1"))
            || (File.Exists(Path.Combine(dir, NvidiaNewExe)) && !File.Exists(Path.Combine(dir, NvidiaExe)));
    }

    /// <summary>Active data folder for the chosen edition (AMD DELUXE uses deluxe\data; NVIDIA v1.1+ uses VIctoryBogdy-NVIDIA\nativa\data).</summary>
    public static string DataRootFor(bool nvidia) => nvidia
        ? (IsNvidiaNative() ? NvidiaNativeDataRoot : Path.Combine(NvidiaRoot, "data"))
        : (IsDeluxeInstalled() ? DeluxeDataRoot : Path.Combine(Root, "data"));

    /// <summary>Active AMD data folder (deluxe\data for V3.2 DELUXE / V3.3+, otherwise data).</summary>
    public static string DataRoot => DataRootFor(nvidia: false);

    /// <summary>The F10 menu's settings file for the chosen edition.</summary>
    public static string SettingsIniFor(bool nvidia) => Path.Combine(DataRootFor(nvidia), "7952987A", "settings.ini");

    /// <summary>The F10 menu's settings file (AMD).</summary>
    public static string SettingsIni => SettingsIniFor(nvidia: false);

    /// <summary>Prefers PowerShell 7 (pwsh.exe) like Bogdy's own launcher; falls back to Windows PowerShell 5.1.</summary>
    public static string FindPowerShell()
    {
        var pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
        if (File.Exists(pf)) return pf;
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "pwsh.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return "powershell.exe";
    }

    /// <summary>
    /// Seeds deluxe\data from existing data\&lt;title&gt;\{saves,storage} and scripts\default-settings.ini
    /// before creating an empty settings.ini (mirrors upstream deluxe.rs:seed so saves are never orphaned).
    /// </summary>
    public static void SeedDeluxeData(string? root = null)
    {
        var dir = root ?? Root;
        var data = Path.Combine(dir, "deluxe", "data");
        if (Directory.Exists(data)) return;

        var staging = Path.Combine(dir, "deluxe", "data.new");
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);

            var legacyData = Path.Combine(dir, "data");
            if (Directory.Exists(legacyData))
            {
                foreach (var titleDir in Directory.EnumerateDirectories(legacyData))
                {
                    var titleName = Path.GetFileName(titleDir);
                    foreach (var part in new[] { "saves", "storage" })
                    {
                        var src = Path.Combine(titleDir, part);
                        if (!Directory.Exists(src)) continue;
                        var dst = Path.Combine(staging, titleName, part);
                        CopyTree(src, dst);
                    }
                }
            }

            var targetTitle = Path.Combine(staging, "7952987A");
            Directory.CreateDirectory(targetTitle);
            var defaultIni = Path.Combine(dir, "scripts", "default-settings.ini");
            var targetIni = Path.Combine(targetTitle, "settings.ini");
            if (File.Exists(defaultIni)) File.Copy(defaultIni, targetIni, overwrite: true);
            else File.WriteAllText(targetIni, "");

            Directory.Move(staging, data);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var sub in Directory.EnumerateDirectories(from))
            CopyTree(sub, Path.Combine(to, Path.GetFileName(sub)));
    }

    /// <summary>Matches Bogdy launcher's deluxe::tag_says: v3.2.x-deluxe or any AMD version >= 3.3.</summary>
    public static bool IsDeluxeTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var trimmed = tag.Trim();
        var dash = trimmed.IndexOf('-');
        var core = dash >= 0 ? trimmed[..dash] : trimmed;
        var pre = dash >= 0 ? trimmed[(dash + 1)..] : "";
        bool HasPre(string word) => pre.Equals(word, StringComparison.OrdinalIgnoreCase)
            || pre.StartsWith(word + ".", StringComparison.OrdinalIgnoreCase);
        if (HasPre("nvidia")) return false;
        if (HasPre("deluxe")) return true;
        var parts = core.TrimStart('v', 'V').Split('.');
        return parts.Length >= 2
            && int.TryParse(parts[0], out var major)
            && int.TryParse(parts[1], out var minor)
            && (major > 3 || (major == 3 && minor >= 3));
    }

    public static bool IsDeluxeInstalled(string? root = null)
    {
        var dir = root ?? Root;
        return Directory.Exists(Path.Combine(dir, "deluxe", "data"))
            || File.Exists(Path.Combine(dir, "deluxe.json"))
            || IsDeluxeTag(InstalledTagFor(nvidia: false));
    }

    /// <summary>The tag of the installed package, or null when none is installed.</summary>
    public static string? InstalledTag => InstalledTagFor(nvidia: false);

    public static string? InstalledTagFor(bool nvidia)
    {
        try
        {
            var path = Path.Combine(RootFor(nvidia), VersionFile);
            if (!File.Exists(path)) return null;
            var tag = File.ReadAllText(path).Trim();
            return tag.Length == 0 ? null : tag;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public sealed record Asset(string Name, string Url, long Size);

    /// <summary>One release: its tag, the zip's file name and the zip's parts in order (one part for a single zip).</summary>
    public sealed record Release(string Tag, string ZipName, IReadOnlyList<Asset> Parts);

    /// <summary>Packages for the chosen graphics card, newest first.</summary>
    public static async Task<IReadOnlyList<Release>> ListAsync(bool nvidia, CancellationToken ct = default)
    {
        var json = await VodkaSource.Http.GetStringAsync(ApiUrl, ct);
        return nvidia ? NvidiaReleases(json) : AmdReleases(json);
    }

    /// <summary>Only the releases tagged like v1.0.2-nvidia; the engine-catalog-nvidia release is not a package.</summary>
    internal static IReadOnlyList<Release> NvidiaReleases(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Release>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = Text(r, "tag_name");
            if (tag.Length < 2 || tag[0] != 'v' || !char.IsDigit(tag[1]) ||
                !tag.EndsWith("-nvidia", StringComparison.OrdinalIgnoreCase)) continue;
            var assets = new List<Asset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var asset in a.EnumerateArray())
                {
                    var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                    assets.Add(new Asset(Text(asset, "name"), Text(asset, "browser_download_url"), size));
                }
            if (PartsOf(assets) is { } parts) list.Add(new Release(tag, parts.zip, parts.files));
        }
        return list;
    }

    internal static IReadOnlyList<Release> AmdReleases(string json)
    {
        // The same feed publishes bogdy-engine.exe for NVIDIA. This
        // installer needs victory-amd.exe, even on a PC with both GPUs.
        static bool IsNvidia(string value) =>
            value.Split('-', '.', '_').Contains("nvidia", StringComparer.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(json);
        var list = new List<Release>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = Text(r, "tag_name");
            if (tag.Length < 2 || tag[0] != 'v' || !char.IsDigit(tag[1]) || IsNvidia(tag)) continue;
            var assets = new List<Asset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var asset in a.EnumerateArray())
                {
                    var name = Text(asset, "name");
                    if (IsNvidia(name)) continue;
                    var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                    assets.Add(new Asset(name, Text(asset, "browser_download_url"), size));
                }
            if (PartsOf(assets) is { } parts) list.Add(new Release(tag, parts.zip, parts.files));
        }
        return list;
    }

    /// <summary>The zip's parts (name.zip.001 ... .NNN, in order), or one single .zip file.</summary>
    internal static (string zip, IReadOnlyList<Asset> files)? PartsOf(IReadOnlyList<Asset> assets)
    {
        var numbered = new List<(Asset Asset, string Zip, int Index)>();
        foreach (var asset in assets)
        {
            var m = Regex.Match(asset.Name, @"^(.+\.zip)\.(\d{3})$", RegexOptions.IgnoreCase);
            if (m.Success) numbered.Add((asset, m.Groups[1].Value, int.Parse(m.Groups[2].Value)));
        }
        foreach (var group in numbered.GroupBy(x => x.Zip, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderBy(x => x.Index).ToList();
            if (ordered.Select((x, i) => x.Index == i + 1).All(ok => ok))
                return (group.Key, ordered.Select(x => x.Asset).ToList());
        }
        if (assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) is { } single)
            return (single.Name, new[] { single });
        return null;
    }

    /// <summary>
    /// Downloads the release's parts into a temporary folder under the launcher's runner folder, joins them into the zip,
    /// unpacks it and copies it into the chosen card's folder. Then writes the game folder and the installed tag, and deletes the
    /// temporary files. Files the player made (data, mods, game-folder.txt) are never overwritten or deleted.
    /// </summary>
    public static async Task InstallAsync(Release release, bool nvidia, string gameFolder, Action<string> log, CancellationToken ct = default)
    {
        var root = RootFor(nvidia);
        var work = Path.Combine(RunnerService.EffectiveRunnersRoot, "downloads", nvidia ? "victory-bogdy-n" : "victory-bogdy");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, release.ZipName);
            using (var output = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                foreach (var part in release.Parts)
                {
                    var file = Path.Combine(work, part.Name);
                    log($"Downloading {part.Name} ({part.Size / (1024 * 1024)} MB)...");
                    await ReleaseDownload.DownloadAsync(VodkaSource.Http, part.Url, file, null, ct);
                    using (var input = File.OpenRead(file)) await input.CopyToAsync(output, ct);
                    File.Delete(file);
                }
            }

            log("Unpacking...");
            var staging = Path.Combine(work, "package");
            ZipFile.ExtractToDirectory(zip, staging);
            File.Delete(zip);
            var source = (nvidia ? FindPackageRoot(staging, NvidiaNewExe) : null)
                         ?? FindPackageRoot(staging, ExeFor(nvidia))
                         ?? throw new InvalidDataException(nvidia ? $"{NvidiaNewExe} / {NvidiaExe} is not in the package." : $"{ExeFor(nvidia)} is not in the package.");

            log($"Copying into {root}...");
            RunnerPackage.RequireRealFolder(root);
            Directory.CreateDirectory(root);
            foreach (var name in new[] { GameFolderFile, VersionFile })
                if (new FileInfo(Path.Combine(root, name)).LinkTarget != null)
                    throw new IOException("Cannot replace linked package metadata: " + name);
            var copied = Merge(source, root, log);
            if (!nvidia && (RunnerInstallPaths.TryGet(Models.RunnerIds.Bogdy, out _) ||
                !string.IsNullOrWhiteSpace(RunnerService.CustomRunnersRoot))) PreparePortableAmd(root);
            File.WriteAllText(Path.Combine(root, GameFolderFile), gameFolder);
            File.WriteAllText(Path.Combine(root, VersionFile), release.Tag);
            log($"{copied} file(s) copied; the player's data and mods are kept.");
            if (!nvidia
                && !File.Exists(Path.Combine(root, Play))
                && !File.Exists(Path.Combine(root, "scripts", "PLAY_AMD.ps1")))
                log($"[!!] {Play} is not in this package.");
            if (nvidia
                && !File.Exists(Path.Combine(root, "scripts", "PLAY_NVIDIA.ps1"))
                && !File.Exists(Path.Combine(root, NvidiaExe)))
                log("[!!] Neither scripts\\PLAY_NVIDIA.ps1 nor bogdy-cli.exe is in this package.");
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log("Temporary files kept: " + work); }
        }
    }

    // The upstream script refers to LocalAppData for its working copies.
    // Resolve those paths relative to the installed package when it is relocated.
    internal static void PreparePortableAmd(string root)
    {
        var script = Path.Combine(root, "scripts", "PLAY_AMD.ps1");
        if (!File.Exists(script)) return;
        RunnerPackage.RequireRealFolder(Path.GetDirectoryName(script)!);
        if (new FileInfo(script).LinkTarget != null) throw new IOException("Cannot change a linked script: " + script);
        var original = File.ReadAllText(script);
        var portable = original
            .Replace("$mine = Join-Path $env:LOCALAPPDATA 'VIctoryBogdy\\deluxe'", "$mine = Join-Path $root 'deluxe'", StringComparison.Ordinal)
            .Replace("$theirs = Join-Path $env:LOCALAPPDATA 'VIctoryBogdy\\data'", "$theirs = Join-Path $root 'data'", StringComparison.Ordinal);
        if (portable != original) File.WriteAllText(script, portable, new UTF8Encoding(false));
    }

    /// <summary>The folder of the unpacked package: the one that holds its program (the zip's root or one folder below it).</summary>
    private static string? FindPackageRoot(string staging, string exe)
    {
        if (File.Exists(Path.Combine(staging, exe))) return staging;
        return Directory.GetDirectories(staging).FirstOrDefault(d => File.Exists(Path.Combine(d, exe)));
    }

    /// <summary>
    /// Copies every file of the package that is new or different. data and mods only get files they do not have yet.
    /// Nothing in the target is deleted. Returns the number of files copied.
    /// </summary>
    private static int Merge(string source, string target, Action<string> log)
    {
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            if (rel.Equals(GameFolderFile, StringComparison.OrdinalIgnoreCase) || rel.Equals(VersionFile, StringComparison.OrdinalIgnoreCase)) continue;
            var top = rel.Split(Path.DirectorySeparatorChar)[0];
            var keepExisting = top.Equals("data", StringComparison.OrdinalIgnoreCase)
                || top.Equals("mods", StringComparison.OrdinalIgnoreCase)
                || top.Equals("deluxe", StringComparison.OrdinalIgnoreCase)
                || top.Equals("nativa", StringComparison.OrdinalIgnoreCase);
            var dest = Path.Combine(target, rel);
            RunnerPackage.RequireRealFolder(Path.GetDirectoryName(dest)!);
            if (new FileInfo(dest).LinkTarget != null) throw new IOException("Cannot replace a linked file: " + dest);
            if (File.Exists(dest) && (keepExisting || SameContent(file, dest))) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
            copied++;
        }
        return copied;
    }

    private static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var fa = File.OpenRead(a);
        using var fb = File.OpenRead(b);
        return SHA256.HashData(fa).AsSpan().SequenceEqual(SHA256.HashData(fb));
    }

    /// <summary>The picture mode the game reads (picture_mode in settings.ini and the launcher's VICTORY_PICTURE_MODE).</summary>
    public static string PictureMode(bool seriesS) => seriesS ? "series-s" : "series-x";

    /// <summary>
    /// Writes the launcher's console into settings.ini, where the game keeps it. A settings file that does not exist yet is
    /// created by the game's first start: the launch passes the mode through VICTORY_PICTURE_MODE until then.
    /// </summary>
    public static void SaveConsole(string mode)
    {
        try
        {
            if (!File.Exists(SettingsIni)) return;
            var text = File.ReadAllText(SettingsIni);
            var updated = Regex.Replace(text, @"(?m)^([ \t]*picture_mode[ \t]*=[ \t]*)[^\r\n;#]*", "${1}" + mode);
            if (updated != text) File.WriteAllText(SettingsIni, updated, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the launch still passes the mode */ }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
