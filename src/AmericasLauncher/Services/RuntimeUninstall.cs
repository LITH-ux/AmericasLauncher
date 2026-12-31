// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;

namespace AmericasLauncher.Services;

/// <summary>Shared helpers for removing installed runtime files and warning RTX 50 owners about MFG Unlocker.</summary>
internal static class RuntimeUninstall
{
    internal const string MfgKey = "MFG";

    internal static bool IsRtx50 => HardwareDetect.IsRtx50(HardwareDetect.Current.Gpu);

    internal static bool ConfirmMfgInstall(Window? owner)
    {
        if (!IsRtx50) return true;
        const string msg =
            "Your GPU is an RTX 50 series card, which supports Multi Frame Generation natively. " +
            "Universal MFG Unlocker is not needed.\n\nInstall it anyway?";
        var result = owner != null
            ? LocBox.Show(owner, msg, "Universal MFG-Unlocker", MessageBoxButton.YesNo, MessageBoxImage.Warning)
            : LocBox.Show(msg, "Universal MFG-Unlocker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        return result == MessageBoxResult.Yes;
    }

    internal static void Remove(string rootDir, string key, string marker)
    {
        if (string.IsNullOrWhiteSpace(rootDir)) return;
        if (key == DlssNeuralRendering.Key)
        {
            TryDeleteFile(Path.Combine(rootDir, "dlss", "nvngx_dlssnr.dll"));
            TryDeleteFile(Path.Combine(rootDir, "dlss", "nvngx_dlssnr.license.txt"));
            return;
        }
        if (string.IsNullOrWhiteSpace(marker)) return;

        // Shared folders (dlss\) hold multiple components: remove only this component's file.
        var parts = marker.Split('\\', '/');
        if (parts.Length == 2 && key is "D3D12" or "DLSSINT8" or "Streamline" or "MFG" or "FSR" or "XeSS")
        {
            var folder = Path.Combine(rootDir, parts[0]);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return;
        }
        TryDeleteFile(Path.Combine(rootDir, marker));
    }

    internal static void TryDeleteFile(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
