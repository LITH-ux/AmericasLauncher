// SPDX-License-Identifier: GPL-2.0-only
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Normalizes Custom Runner repository URLs for GitHub, git.gtahub.st (Gitea/Forgejo),
/// and Radicle (app.radicle.at, app.radicle.xyz, radicle.network, seed nodes, or rad:&lt;rid&gt;).
/// </summary>
public static partial class CustomGitUrl
{
    public const string DefaultRadicleSeed = "seed.radicle.at";

    public static string Normalize(string? input)
    {
        var raw = (input ?? "").Trim().TrimEnd('/');
        if (raw.Length == 0) return "";

        // Bare Radicle RID: rad:z2K8fticzSEZb5PF9YDFk2GHY3V3b
        var bare = BareRadicleRegex().Match(raw);
        if (bare.Success)
            return $"https://{DefaultRadicleSeed}/{bare.Groups[1].Value}.git";

        // Explorer URL: https://app.radicle.at/nodes/seed.radicle.at/rad:z2K8...[/tree/...]
        // Also covers app.radicle.xyz, radicle.network, or any custom Radicle explorer.
        var explorer = RadicleExplorerRegex().Match(raw);
        if (explorer.Success)
        {
            var seed = explorer.Groups[1].Value.TrimEnd('/');
            var rid = explorer.Groups[2].Value;
            return $"https://{seed}/{rid}.git";
        }

        // Direct Radicle seed URL with rad: prefix: https://seed.radicle.at/rad:z2K8...[/...]
        var direct = RadicleDirectRegex().Match(raw);
        if (direct.Success)
        {
            var host = direct.Groups[1].Value;
            var rid = direct.Groups[2].Value;
            return $"https://{host}/{rid}.git";
        }

        // Already a Radicle git endpoint like https://seed.radicle.at/z2K8....git
        if (RadicleGitEndpointRegex().IsMatch(raw))
            return raw.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? raw : raw + ".git";

        if (raw.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4];
        return raw;
    }

    public static bool IsRadicle(string? url) =>
        !string.IsNullOrWhiteSpace(url) && RadicleGitEndpointRegex().IsMatch(url.Trim());

    [GeneratedRegex(@"^rad:(z[1-9A-HJ-NP-Za-km-z]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex BareRadicleRegex();

    [GeneratedRegex(@"^https?://[^/]+/nodes/([^/]+)/rad:(z[1-9A-HJ-NP-Za-km-z]+)(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex RadicleExplorerRegex();

    [GeneratedRegex(@"^https?://([^/]+)/rad:(z[1-9A-HJ-NP-Za-km-z]+)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex RadicleDirectRegex();

    [GeneratedRegex(@"^https?://[^/]*radicle[^/]*/(z[1-9A-HJ-NP-Za-km-z]+)(?:\.git)?$", RegexOptions.IgnoreCase)]
    private static partial Regex RadicleGitEndpointRegex();
}
