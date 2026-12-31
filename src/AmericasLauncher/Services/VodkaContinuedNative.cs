// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Vodka Continued's experimental native renderer (1.1.2 or newer). It is another program, native\vodka-native.exe,
/// that Play starts instead of vodka-continued.exe, the way Vodka Continued's own launcher does: the same LARP_*
/// variables, plus the console, stream/card budget, and VODKA_NATIVE_VISE identity so VISE loads in native mode.
/// </summary>
public static class VodkaContinuedNative
{
    /// <summary>Kept with the launch options. It is AL's own switch and is not passed to the game.</summary>
    public const string OptionName = "AL_RENDERER";
    public const string OptionValue = "native";

    private const string ProxyDll = "xinput1_4.dll";
    private const string CoreDll = "vise_core.dll";
    private static readonly byte[] BootstrapMarker = "vise_core_bootstrap\0"u8.ToArray();
    private static readonly byte[] FlagMarker = Encoding.Unicode.GetBytes("VISE_XINPUT_NO_BOOTSTRAP\0");

    public static bool IsChosen(RunnerProfile profile, RunnerLaunchOptions? options) =>
        profile.Definition.Id == RunnerIds.VodkaContinued && options != null
        && options.Env.Any(pair => pair.Key.Equals(OptionName, StringComparison.OrdinalIgnoreCase)
            && pair.Value.Equals(OptionValue, StringComparison.OrdinalIgnoreCase));

    public static string ExePath(string runnerFolder) => Path.Combine(runnerFolder, "native", "vodka-native.exe");

    /// <summary>Why this PC cannot run it, or null. The renderer itself checks the rest of the card.</summary>
    public static string? Refusal(string gpuArchitecture, int windowsBuild)
    {
        if (gpuArchitecture == "AMD RDNA 2") return "The native renderer does not work on Radeon RX 6000 cards.";
        return windowsBuild < 26100 ? "The native renderer needs Windows 11 24H2 or newer." : null;
    }

    /// <summary>
    /// Mirrors Vodka Continued's mods/installed.rs::native_vise_identity: verifies the active xinput1_4.dll is
    /// genuinely the VISE proxy and returns "&lt;PROXY_SHA256_UPPER&gt;:&lt;CORE_SHA256_UPPER&gt;" so vodka-native.exe loads it.
    /// Returns null when VISE is not installed, disabled, or cannot be verified.
    /// </summary>
    internal static string? NativeViseIdentity(string runnerFolder)
    {
        try
        {
            var corePath = Path.Combine(runnerFolder, CoreDll);
            var proxyPath = Path.Combine(runnerFolder, ProxyDll);
            if (!File.Exists(corePath) || !File.Exists(proxyPath)) return null;

            var info = new FileInfo(proxyPath);
            if (info.Length > 16 * 1024 * 1024) return null;

            var proxyBytes = File.ReadAllBytes(proxyPath);
            if (proxyBytes.Length < 2 || proxyBytes[0] != (byte)'M' || proxyBytes[1] != (byte)'Z') return null;
            if (proxyBytes.AsSpan().IndexOf(BootstrapMarker) < 0) return null;
            if (proxyBytes.AsSpan().IndexOf(FlagMarker) < 0) return null;

            var proxyHash = Convert.ToHexString(SHA256.HashData(proxyBytes));
            using var coreStream = File.OpenRead(corePath);
            var coreHash = Convert.ToHexString(SHA256.HashData(coreStream));
            return $"{proxyHash}:{coreHash}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The program and arguments of a native start. <paramref name="env"/> is the environment Play built; the
    /// variables only the native renderer reads are added to it.
    /// </summary>
    internal static (string Exe, string Args) Start(string runnerFolder, string gameExe, string extraArgs,
        string consoleMode, bool nvidia, Dictionary<string, string?> env)
    {
        var exe = ExePath(runnerFolder);
        if (!File.Exists(exe))
            throw new FileNotFoundException("The native renderer is missing. Install Vodka Continued 1.1.2 or newer.", exe);

        if (consoleMode != "off")
        {
            var larpConsole = consoleMode.Trim().ToLowerInvariant() switch
            {
                "s" or "series-s" => "series-s",
                "ps5p" or "ps5-pro" => "ps5-pro",
                _ => "series-x",
            };
            env.TryAdd("LARP_CONSOLE", larpConsole);
        }
        var words = extraArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var streamAt = Array.IndexOf(words, "--stream-budget");
        if (streamAt >= 0 && streamAt + 1 < words.Length && words[streamAt + 1].All(char.IsDigit))
            env.TryAdd("LARP_STREAM_BUDGET_MB", words[streamAt + 1]);

        var extraNativeArgs = new StringBuilder();
        var cardAt = Array.IndexOf(words, "--card-budget");
        if (cardAt >= 0 && cardAt + 1 < words.Length && words[cardAt + 1].All(char.IsDigit))
        {
            env.TryAdd("LARP_CARD_BUDGET_MB", words[cardAt + 1]);
            extraNativeArgs.Append(" --card-budget ").Append(words[cardAt + 1]);
        }
        if (env.TryGetValue("LARP_D3D12_DRED", out var dred) && dred == "1"
            && !words.Any(w => w.Equals("--dred", StringComparison.OrdinalIgnoreCase)))
            extraNativeArgs.Append(" --dred full");
        if (!(env.TryGetValue("LARP_LAZY_PIPELINES", out var lazy) && lazy == "1"))
            extraNativeArgs.Append(" --warmup-learned");
        if (!words.Any(w => w.Equals("-skipToIIS", StringComparison.OrdinalIgnoreCase)))
            extraNativeArgs.Append(" --intro show");

        // Enable verified VISE proxy loading in native mode (fixes #1359).
        env.Remove("VODKA_NATIVE_VISE");
        var noMods = env.TryGetValue("LARP_NO_MODS", out var nm) && nm == "1";
        if (!noMods && NativeViseIdentity(runnerFolder) is { } identity)
            env["VODKA_NATIVE_VISE"] = identity;

        // Its prepared program and shader pack go beside the shader cache. Its saves stay in LARP_DATA_DIR.
        if (env.GetValueOrDefault("LARP_CACHE_DIR") is { Length: > 0 } cache)
            env.TryAdd("VODKA_NATIVE_ROOT", Path.Combine(cache, "native"));

        var game = Path.GetDirectoryName(gameExe)!.TrimEnd('\\', '/');
        return (exe, $"play \"{game}\" --hosted" + (nvidia ? " --nvidia" : "") + extraNativeArgs);
    }
}
