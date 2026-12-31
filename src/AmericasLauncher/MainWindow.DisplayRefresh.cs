// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _displayRefreshInit;

    private void InitializeDisplayRefreshSettings()
    {
        DisplayRefreshService.RestoreFromCrashIfNeeded();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DisplayRefreshService.Restore();
        Closed += (_, _) => DisplayRefreshService.Restore();

        if (TempRefreshRateToggle == null || TempRefreshRateMonitorBox == null || TempRefreshRateHzBox == null)
            return;

        _displayRefreshInit = true;
        try
        {
            TempRefreshRateToggle.IsChecked = _config.TempRefreshRateEnabled;
            TempRefreshRateToggle.Content = _config.TempRefreshRateEnabled
                ? "Temporary display refresh rate: ON"
                : "Temporary display refresh rate: OFF";
            RefreshDisplayRefreshControls();
        }
        finally
        {
            _displayRefreshInit = false;
        }
    }

    private void RefreshDisplayRefreshControls()
    {
        if (TempRefreshRateMonitorBox == null || TempRefreshRateHzBox == null) return;
        var monitors = DisplayRefreshService.GetMonitors();
        TempRefreshRateMonitorBox.Items.Clear();
        ComboBoxItem? match = null;
        foreach (var m in monitors)
        {
            var item = new ComboBoxItem { Content = m.DisplayText, Tag = m.DeviceName };
            TempRefreshRateMonitorBox.Items.Add(item);
            if (string.Equals(m.DeviceName, _config.TempRefreshRateMonitor, StringComparison.OrdinalIgnoreCase))
                match = item;
        }
        TempRefreshRateMonitorBox.SelectedItem = match ?? (TempRefreshRateMonitorBox.Items.Count > 0 ? TempRefreshRateMonitorBox.Items[0] : null);
        PopulateRefreshRateOptions();
    }

    private void PopulateRefreshRateOptions()
    {
        if (TempRefreshRateHzBox == null) return;
        TempRefreshRateHzBox.Items.Clear();
        if (TempRefreshRateMonitorBox.SelectedItem is not ComboBoxItem { Tag: string deviceName }) return;
        var rates = DisplayRefreshService.GetRefreshRates(deviceName);
        ComboBoxItem? match = null;
        foreach (var hz in rates)
        {
            var item = new ComboBoxItem { Content = $"{hz} Hz", Tag = hz };
            TempRefreshRateHzBox.Items.Add(item);
            if (hz == _config.TempRefreshRateHz) match = item;
        }
        TempRefreshRateHzBox.SelectedItem = match
            ?? TempRefreshRateHzBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is int v && v == 60)
            ?? (TempRefreshRateHzBox.Items.Count > 0 ? TempRefreshRateHzBox.Items[0] : null);
    }

    private void TempRefreshRate_Changed(object sender, RoutedEventArgs e)
    {
        if (_displayRefreshInit || TempRefreshRateToggle == null) return;
        var on = TempRefreshRateToggle.IsChecked == true;
        _config.TempRefreshRateEnabled = on;
        TempRefreshRateToggle.Content = on
            ? "Temporary display refresh rate: ON"
            : "Temporary display refresh rate: OFF";
        if (on && TempRefreshRateMonitorBox.SelectedItem is ComboBoxItem { Tag: string dev })
            _config.TempRefreshRateMonitor = dev;
        if (on && TempRefreshRateHzBox.SelectedItem is ComboBoxItem { Tag: int hz })
            _config.TempRefreshRateHz = hz;
        if (!on) DisplayRefreshService.Restore();
        _configService.Save(_config);
    }

    private void TempRefreshRateMonitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_displayRefreshInit || TempRefreshRateMonitorBox.SelectedItem is not ComboBoxItem { Tag: string dev }) return;
        _config.TempRefreshRateMonitor = dev;
        _displayRefreshInit = true;
        try { PopulateRefreshRateOptions(); }
        finally { _displayRefreshInit = false; }
        if (TempRefreshRateHzBox.SelectedItem is ComboBoxItem { Tag: int hz })
            _config.TempRefreshRateHz = hz;
        _configService.Save(_config);
    }

    private void TempRefreshRateHz_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_displayRefreshInit || TempRefreshRateHzBox.SelectedItem is not ComboBoxItem { Tag: int hz }) return;
        _config.TempRefreshRateHz = hz;
        _configService.Save(_config);
    }

    private void TempRefreshRateRestore_Click(object sender, RoutedEventArgs e)
    {
        var restored = DisplayRefreshService.Restore();
        LocBox.Show(
            restored ? "The display refresh rate was restored." : "No temporary refresh rate change is active.",
            "Display refresh rate",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
