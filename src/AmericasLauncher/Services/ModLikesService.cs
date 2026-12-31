// SPDX-License-Identifier: GPL-2.0-only
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Client for the Cloudflare Workers + D1 global mod likes API (see services/mod-likes-worker).
/// When Endpoint is empty or unreachable, calls return gracefully and local state continues working.
/// </summary>
public static partial class ModLikesService
{
    /// <summary>
    /// Set this to your deployed Cloudflare Worker URL, e.g.
    /// "https://americas-launcher-mod-likes.your-subdomain.workers.dev"
    /// </summary>
    public const string Endpoint = "https://americas-launcher-mod-likes.djleavle.workers.dev";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint);

    public static string NormalizeModId(string name)
    {
        var raw = (name ?? "").Trim().ToLowerInvariant();
        var slug = NonSlugRegex().Replace(raw, "-").Trim('-');
        if (slug.Length > 64) slug = slug[..64].Trim('-');
        return slug.Length == 0 ? "mod" : slug;
    }

    public static async Task<Dictionary<string, int>?> FetchAllAsync(CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        try
        {
            var url = Endpoint.TrimEnd('/') + "/likes";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<Dictionary<string, int>>(json);
        }
        catch { return null; }
    }

    public static async Task<int?> SetLikeAsync(string modId, string clientId, bool like, CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        try
        {
            var url = Endpoint.TrimEnd('/') + "/like";
            var payload = JsonSerializer.Serialize(new
            {
                modId = NormalizeModId(modId),
                clientId,
                action = like ? "like" : "unlike",
            });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("count", out var c) && c.TryGetInt32(out var count))
                return Math.Max(0, count);
            return null;
        }
        catch { return null; }
    }

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();
}
