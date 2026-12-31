// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Parses and updates documented Larp/Vodka/Tequila settings.ini files while preserving
/// all comments, section headers, and unknown keys.
/// </summary>
public static partial class IniSettingsSchema
{
    public sealed record SettingEntry(
        string Section,
        string Key,
        string Label,
        string Description,
        string[] Choices,
        string CurrentValue,
        bool IsCommented);

    public static List<SettingEntry> ParseFile(string path)
    {
        var result = new List<SettingEntry>();
        if (!File.Exists(path)) return result;

        var section = "";
        var commentLines = new List<string>();
        string[]? pendingChoices = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                commentLines.Clear();
                pendingChoices = null;
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                commentLines.Clear();
                pendingChoices = null;
                continue;
            }

            if (line.StartsWith(';') || line.StartsWith('#'))
            {
                var text = line[1..].Trim();
                // Check for a commented-out assignment like "; frame_rate = 60"
                var commentedKv = KeyValueRegex().Match(text);
                if (pendingChoices != null && commentedKv.Success && !text.StartsWith("Values:", StringComparison.OrdinalIgnoreCase))
                {
                    var key = commentedKv.Groups[1].Value.Trim();
                    var val = commentedKv.Groups[2].Value.Trim();
                    if (IsValidKey(key) && seen.Add($"{section}|{key}"))
                    {
                        var (label, desc) = ParseComment(commentLines, key);
                        result.Add(new SettingEntry(section, key, label, desc, pendingChoices, val, true));
                    }
                    commentLines.Clear();
                    pendingChoices = null;
                    continue;
                }

                if (text.StartsWith("Values:", StringComparison.OrdinalIgnoreCase))
                {
                    pendingChoices = ParseValues(text);
                }
                else if (text.Length > 0)
                {
                    commentLines.Add(text);
                }
                continue;
            }

            var kv = KeyValueRegex().Match(line);
            if (kv.Success)
            {
                var key = kv.Groups[1].Value.Trim();
                var val = kv.Groups[2].Value.Trim();
                if (IsValidKey(key) && seen.Add($"{section}|{key}"))
                {
                    var (label, desc) = ParseComment(commentLines, key);
                    var choices = pendingChoices ?? InferChoices(val);
                    result.Add(new SettingEntry(section, key, label, desc, choices, val, false));
                }
            }
            commentLines.Clear();
            pendingChoices = null;
        }

        return result;
    }

    public static void WriteUpdates(string path, IReadOnlyDictionary<string, string> updates, IReadOnlyDictionary<string, string>? keySections = null)
    {
        if (updates.Count == 0) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']')) continue;

            var isComment = trimmed.StartsWith(';') || trimmed.StartsWith('#');
            var body = isComment ? trimmed[1..].Trim() : trimmed;
            if (body.StartsWith("Values:", StringComparison.OrdinalIgnoreCase)) continue;

            var m = KeyValueRegex().Match(body);
            if (!m.Success) continue;
            var key = m.Groups[1].Value.Trim();
            if (!updates.TryGetValue(key, out var newVal)) continue;
            if (!isComment || (i > 0 && lines[i - 1].TrimStart().StartsWith("; Values:", StringComparison.OrdinalIgnoreCase)))
            {
                lines[i] = $"{key} = {newVal}";
                applied.Add(key);
            }
        }

        foreach (var (key, val) in updates)
        {
            if (applied.Contains(key)) continue;
            var targetSection = keySections != null && keySections.TryGetValue(key, out var s) && !string.IsNullOrWhiteSpace(s)
                ? s.ToLowerInvariant()
                : "picture";
            var secHeader = $"[{targetSection}]";
            var secIdx = lines.FindIndex(l => l.Trim().Equals(secHeader, StringComparison.OrdinalIgnoreCase));
            if (secIdx >= 0)
            {
                var insertAt = secIdx + 1;
                while (insertAt < lines.Count && !lines[insertAt].Trim().StartsWith('['))
                    insertAt++;
                lines.Insert(insertAt, $"{key} = {val}");
            }
            else
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add(secHeader);
                lines.Add($"{key} = {val}");
            }
        }

        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    private static bool IsValidKey(string key) =>
        key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static (string Label, string Description) ParseComment(List<string> comments, string key)
    {
        if (comments.Count == 0)
            return (PrettifyKey(key), "");

        var combined = string.Join(" ", comments).Trim();
        var dot = combined.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0 && dot <= 64)
            return (combined[..dot].Trim(), combined[(dot + 2)..].Trim());
        if (combined.EndsWith('.') && combined.Length <= 64)
            return (combined[..^1].Trim(), "");
        return (PrettifyKey(key), combined);
    }

    public static string PrettifyKey(string key)
    {
        var words = key.Split('_', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i].ToLowerInvariant();
            words[i] = w switch
            {
                "dlss" => "DLSS", "fsr" => "FSR", "xess" => "XeSS", "hdr" => "HDR", "hud" => "HUD",
                "rt" => "RT", "rr" => "RR", "nr" => "NR", "rtao" => "RTAO", "fov" => "FOV",
                "gpu" => "GPU", "cpu" => "CPU", "vram" => "VRAM", "cvv" => "CVV", "hw" => "HW",
                "ev" => "EV", "lod" => "LOD", "taa" => "TAA", "vrs" => "VRS", "msaa" => "MSAA",
                "ssr" => "SSR", "ssro" => "SSRO", "hd" => "HD", "ao" => "AO", "fps" => "FPS",
                "nvapi" => "NVAPI", "dsp" => "DSP", "ui" => "UI",
                _ => char.ToUpperInvariant(w[0]) + w[1..],
            };
        }
        return string.Join(" ", words);
    }

    private static string[] ParseValues(string line)
    {
        // Strip leading "Values:" and trailing description starting at ". "
        var body = line["Values:".Length..].Trim();
        var stop = body.IndexOf(". ", StringComparison.Ordinal);
        if (stop >= 0) body = body[..stop];
        body = body.TrimEnd('.');

        // Check for numeric range like "default, 70 to 120"
        var range = RangeRegex().Match(body);
        if (range.Success
            && int.TryParse(range.Groups[1].Value, out var min)
            && int.TryParse(range.Groups[2].Value, out var max)
            && max > min && max - min <= 200)
        {
            var step = (max - min) > 60 ? 5 : (max - min) > 25 ? 2 : 1;
            var list = new List<string> { "default" };
            for (var n = min; n <= max; n += step)
                list.Add(n.ToString());
            if (list[^1] != max.ToString()) list.Add(max.ToString());
            return list.ToArray();
        }

        var parts = body.Split(',')
            .Select(p => p.Trim())
            .Where(p => p.Length > 0 && p.Length <= 40)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return parts.Length > 0 ? parts : ["default", "off", "on"];
    }

    private static string[] InferChoices(string current)
    {
        var low = current.Trim().ToLowerInvariant();
        if (low is "on" or "off") return ["default", "off", "on"];
        if (low.Length == 0 || low == "default") return ["default", "off", "on"];
        return ["default", current];
    }

    [GeneratedRegex(@"^([a-z][a-z0-9_]*)\s*=\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex KeyValueRegex();

    [GeneratedRegex(@"(\d+)\s+to\s+(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RangeRegex();
}
