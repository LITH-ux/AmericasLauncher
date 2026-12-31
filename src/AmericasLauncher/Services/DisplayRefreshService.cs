// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// Temporarily changes one monitor's refresh rate while a game session runs and restores
/// the original rate on normal exit, launcher shutdown, or next launch after a crash.
/// Uses ChangeDisplaySettingsEx with flags=0 so changes are never written to the registry.
/// </summary>
public static class DisplayRefreshService
{
    public sealed record MonitorInfo(string DeviceName, string FriendlyName, int Width, int Height, int BitsPerPel, int CurrentHz)
    {
        public string DisplayText => string.IsNullOrWhiteSpace(FriendlyName)
            ? $"{ShortName} ({Width}×{Height} @ {CurrentHz} Hz)"
            : $"{ShortName} — {FriendlyName} ({Width}×{Height} @ {CurrentHz} Hz)";

        public string ShortName => DeviceName.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? DeviceName[4..]
            : DeviceName;
    }

    private sealed record SavedState(string DeviceName, int OriginalHz, int Width, int Height, int BitsPerPel);

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
    private const int DM_BITSPERPEL = 0x00040000;
    private const int DM_PELSWIDTH = 0x00080000;
    private const int DM_PELSHEIGHT = 0x00100000;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;
    private const int DISP_CHANGE_SUCCESSFUL = 0;

    private static readonly object Gate = new();
    private static SavedState? _active;
    private static string RecoveryFile => Path.Combine(Paths.Root, "display-restore.json");

    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var result = new List<MonitorInfo>();
        try
        {
            for (uint i = 0; ; i++)
            {
                var adapter = NewDisplayDevice();
                if (!EnumDisplayDevicesW(null, i, ref adapter, 0)) break;
                if ((adapter.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

                var mode = NewDevMode();
                if (!EnumDisplaySettingsW(adapter.DeviceName, ENUM_CURRENT_SETTINGS, ref mode)) continue;

                var monitor = NewDisplayDevice();
                var friendly = EnumDisplayDevicesW(adapter.DeviceName, 0, ref monitor, 0)
                    ? monitor.DeviceString
                    : adapter.DeviceString;

                result.Add(new MonitorInfo(
                    adapter.DeviceName,
                    friendly?.Trim() ?? "",
                    (int)mode.dmPelsWidth,
                    (int)mode.dmPelsHeight,
                    (int)mode.dmBitsPerPel,
                    (int)mode.dmDisplayFrequency));
            }
        }
        catch { }
        return result;
    }

    public static IReadOnlyList<int> GetRefreshRates(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return [];
        var rates = new SortedSet<int>();
        try
        {
            var current = NewDevMode();
            if (!EnumDisplaySettingsW(deviceName, ENUM_CURRENT_SETTINGS, ref current)) return [];

            for (int i = 0; ; i++)
            {
                var mode = NewDevMode();
                if (!EnumDisplaySettingsW(deviceName, i, ref mode)) break;
                if (mode.dmPelsWidth == current.dmPelsWidth
                    && mode.dmPelsHeight == current.dmPelsHeight
                    && mode.dmBitsPerPel == current.dmBitsPerPel
                    && mode.dmDisplayFrequency > 0)
                {
                    rates.Add((int)mode.dmDisplayFrequency);
                }
            }
        }
        catch { }
        return rates.ToList();
    }

    public static bool IsActive
    {
        get { lock (Gate) return _active != null; }
    }

    public static void ApplyForSession(AppConfig config)
    {
        if (!config.TempRefreshRateEnabled
            || string.IsNullOrWhiteSpace(config.TempRefreshRateMonitor)
            || config.TempRefreshRateHz <= 0)
            return;

        lock (Gate)
        {
            if (_active != null) return;
            try
            {
                var current = NewDevMode();
                if (!EnumDisplaySettingsW(config.TempRefreshRateMonitor, ENUM_CURRENT_SETTINGS, ref current))
                    return;
                if (current.dmDisplayFrequency == config.TempRefreshRateHz)
                    return;

                var saved = new SavedState(
                    config.TempRefreshRateMonitor,
                    (int)current.dmDisplayFrequency,
                    (int)current.dmPelsWidth,
                    (int)current.dmPelsHeight,
                    (int)current.dmBitsPerPel);

                // Persist before changing so a crash/forced kill can restore on next launch.
                try
                {
                    Directory.CreateDirectory(Paths.Root);
                    File.WriteAllText(RecoveryFile, JsonSerializer.Serialize(saved));
                }
                catch { }

                var target = current;
                target.dmFields = DM_DISPLAYFREQUENCY | DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL;
                target.dmDisplayFrequency = (uint)config.TempRefreshRateHz;
                if (ChangeDisplaySettingsExW(config.TempRefreshRateMonitor, ref target, IntPtr.Zero, 0, IntPtr.Zero) == DISP_CHANGE_SUCCESSFUL)
                    _active = saved;
                else
                    TryDeleteRecoveryFile();
            }
            catch { TryDeleteRecoveryFile(); }
        }
    }

    public static bool Restore()
    {
        lock (Gate)
        {
            var saved = _active ?? ReadRecoveryFile();
            if (saved == null) return false;
            try
            {
                var mode = NewDevMode();
                if (EnumDisplaySettingsW(saved.DeviceName, ENUM_CURRENT_SETTINGS, ref mode))
                {
                    mode.dmFields = DM_DISPLAYFREQUENCY | DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL;
                    mode.dmPelsWidth = (uint)saved.Width;
                    mode.dmPelsHeight = (uint)saved.Height;
                    mode.dmBitsPerPel = (uint)saved.BitsPerPel;
                    mode.dmDisplayFrequency = (uint)saved.OriginalHz;
                    ChangeDisplaySettingsExW(saved.DeviceName, ref mode, IntPtr.Zero, 0, IntPtr.Zero);
                }
                _active = null;
                TryDeleteRecoveryFile();
                return true;
            }
            catch { return false; }
        }
    }

    public static void RestoreFromCrashIfNeeded()
    {
        lock (Gate)
        {
            if (_active == null && File.Exists(RecoveryFile))
                Restore();
        }
    }

    private static SavedState? ReadRecoveryFile()
    {
        try
        {
            if (!File.Exists(RecoveryFile)) return null;
            return JsonSerializer.Deserialize<SavedState>(File.ReadAllText(RecoveryFile));
        }
        catch { return null; }
    }

    private static void TryDeleteRecoveryFile()
    {
        try { if (File.Exists(RecoveryFile)) File.Delete(RecoveryFile); }
        catch { }
    }

    private static DISPLAY_DEVICEW NewDisplayDevice() => new() { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
    private static DEVMODEW NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string lpszDeviceName, ref DEVMODEW lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICEW
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
}
