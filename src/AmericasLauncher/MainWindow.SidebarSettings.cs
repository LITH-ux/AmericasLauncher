// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Shared modern Game Settings dialog with a WingVIn-style left sidebar rail,
/// live search box across all sections, ComboBoxItem dropdowns (for ModernComboBox),
/// and a fixed Save/Close footer. Used by Tequila and Vodka Continued.
/// </summary>
public partial class MainWindow
{
    private sealed record SettingsSectionTab(
        string Id,
        string Title,
        string Subtitle,
        string Icon,
        List<SettingsControlRow> Rows);

    private sealed record SettingsControlRow(
        string Label,
        string SearchText,
        UIElement Element,
        string? Group = null);

    private static string FormatSettingChoice(string value) => value switch
    {
        "default" => "Default",
        "ultrawide" => "Ultrawide (native)",
        "dlss" => "DLSS", "fsr" => "FSR", "fsr4" => "FSR 4", "xess" => "XeSS",
        "rcas" => "RCAS", "cas" => "CAS", "nis" => "NIS",
        "series-s" => "Series S", "series-x" => "Series X",
        "on" => "On", "off" => "Off", "boost" => "Boost",
        "borderless" => "Borderless", "windowed" => "Windowed", "fullscreen" => "Fullscreen",
        "hardware" => "Hardware", "software" => "Software",
        "lite" => "Lite", "full" => "Full",
        "tequila" => "Tequila (Liquid Glass)", "game" => "Game style",
        "auto" => "Auto", "manual" => "Manual",
        "native" => "Native", "ultra quality" => "Ultra Quality", "quality" => "Quality",
        "balanced" => "Balanced", "performance" => "Performance", "ultra performance" => "Ultra Performance",
        _ => value.Length > 0 && char.IsLetter(value[0]) ? char.ToUpperInvariant(value[0]) + value[1..] : value,
    };

    private Window ShowSidebarSettingsDialog(
        string title,
        string subtitlePath,
        string statusNote,
        List<SettingsSectionTab> sections,
        Action<TextBlock> onSave,
        Action<TextBlock> onOpenFile,
        (string Label, Func<Task<string>> Action)? extraLeftButton = null)
    {
        var win = NewDialog(title, Math.Min(1080, SystemParameters.WorkArea.Width - 40), Math.Min(740, SystemParameters.WorkArea.Height - 40));
        win.MinWidth = 820;
        win.MinHeight = 520;

        var statusText = new TextBlock
        {
            Text = statusNote,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            Margin = new Thickness(0, 8, 0, 0),
        };

        var searchBox = new TextBox
        {
            Style = (Style)FindResource("ModernTextBox"),
            Width = 250,
            Height = 32,
            Padding = new Thickness(10, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Filter settings across all sections",
        };
        var searchHint = new TextBlock
        {
            Text = "Search settings...",
            FontSize = 12,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            IsHitTestVisible = false,
        };
        var searchHost = new Grid { Width = 250, VerticalAlignment = VerticalAlignment.Center };
        searchHost.Children.Add(searchBox);
        searchHost.Children.Add(searchHint);

        var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(searchHost, Dock.Right);
        headerDock.Children.Add(searchHost);
        var headerText = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        headerText.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrushes.Get("Text.Heading"),
        });
        headerText.Children.Add(new TextBlock
        {
            Text = subtitlePath,
            FontSize = 11.5,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        headerDock.Children.Add(headerText);

        var sidebarStack = new StackPanel();
        var sidebarBorder = new Border
        {
            Width = 225,
            Background = ThemeBrushes.Get("Surface.Field"),
            BorderBrush = ThemeBrushes.Get("Border.Card"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = sidebarStack,
            },
        };

        var contentStack = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        var contentScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = contentStack,
        };

        var navButtons = new List<(SettingsSectionTab Tab, Button Btn)>();
        var activeCardStacks = new List<StackPanel>();
        var activeTab = sections.FirstOrDefault();

        void Render()
        {
            var query = (searchBox.Text ?? "").Trim();
            searchHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var (tab, btn) in navButtons)
            {
                var active = query.Length == 0 && ReferenceEquals(tab, activeTab);
                btn.Background = active ? ThemeBrushes.Get("Surface.Selected") : Brushes.Transparent;
                btn.BorderBrush = active ? ThemeBrushes.Get("Border.InputHover") : Brushes.Transparent;
            }

            // Detach every row.Element from previous card StackPanels so WPF never throws
            // "Specified element is already the logical child of another element".
            foreach (var cs in activeCardStacks)
                cs.Children.Clear();
            activeCardStacks.Clear();
            contentStack.Children.Clear();
            if (query.Length > 0)
            {
                var matches = new List<(SettingsSectionTab Tab, SettingsControlRow Row)>();
                foreach (var tab in sections)
                    foreach (var row in tab.Rows)
                        if (row.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase))
                            matches.Add((tab, row));

                contentStack.Children.Add(new TextBlock
                {
                    Text = $"Search results ({matches.Count})",
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ThemeBrushes.Get("Text.Heading"),
                    Margin = new Thickness(2, 0, 0, 10),
                });

                if (matches.Count == 0)
                {
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = $"No settings matching \"{query}\".",
                        FontSize = 13,
                        Foreground = ThemeBrushes.Get("Text.Muted"),
                        Margin = new Thickness(2, 6, 0, 0),
                    });
                    return;
                }

                foreach (var group in matches.GroupBy(m => m.Tab))
                {
                    var cardStack = new StackPanel();
                    activeCardStacks.Add(cardStack);
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = group.Key.Title,
                        FontSize = 13.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = ThemeBrushes.Get("Text.Heading"),
                        Margin = new Thickness(0, 0, 0, 8),
                    });
                    foreach (var (_, row) in group)
                    {
                        if (row.Element is FrameworkElement { Parent: Panel oldParent })
                            oldParent.Children.Remove(row.Element);
                        cardStack.Children.Add(row.Element);
                    }
                    contentStack.Children.Add(WrapSettingsCard(cardStack));
                }
            }
            else if (activeTab != null)
            {
                contentStack.Children.Add(new TextBlock
                {
                    Text = activeTab.Title,
                    FontSize = 16,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ThemeBrushes.Get("Text.Heading"),
                    Margin = new Thickness(2, 0, 0, 2),
                });
                contentStack.Children.Add(new TextBlock
                {
                    Text = activeTab.Subtitle,
                    FontSize = 12,
                    Foreground = ThemeBrushes.Get("Text.Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(2, 0, 0, 12),
                });

                var hasGroups = activeTab.Rows.Any(r => !string.IsNullOrWhiteSpace(r.Group));
                if (hasGroups)
                {
                    foreach (var grp in activeTab.Rows.GroupBy(r => string.IsNullOrWhiteSpace(r.Group) ? "General" : r.Group!))
                    {
                        var cardStack = new StackPanel();
                        activeCardStacks.Add(cardStack);
                        cardStack.Children.Add(new TextBlock
                        {
                            Text = grp.Key,
                            FontSize = 13.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = ThemeBrushes.Get("Text.Heading"),
                            Margin = new Thickness(0, 0, 0, 10),
                        });
                        foreach (var row in grp)
                        {
                            if (row.Element is FrameworkElement { Parent: Panel oldParent })
                                oldParent.Children.Remove(row.Element);
                            cardStack.Children.Add(row.Element);
                        }
                        contentStack.Children.Add(WrapSettingsCard(cardStack));
                    }
                }
                else
                {
                    var cardStack = new StackPanel();
                    activeCardStacks.Add(cardStack);
                    foreach (var row in activeTab.Rows)
                    {
                        if (row.Element is FrameworkElement { Parent: Panel oldParent })
                            oldParent.Children.Remove(row.Element);
                        cardStack.Children.Add(row.Element);
                    }
                    contentStack.Children.Add(WrapSettingsCard(cardStack));
                }
            }
            contentScroll.ScrollToTop();
        }

        foreach (var tab in sections)
        {
            var inner = new DockPanel();
            var countBadge = new Border
            {
                Background = ThemeBrushes.Get("Surface.Inset"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = tab.Rows.Count.ToString(),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ThemeBrushes.Get("Text.Muted"),
                },
            };
            DockPanel.SetDock(countBadge, Dock.Right);
            inner.Children.Add(countBadge);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = tab.Icon,
                FontFamily = (FontFamily)FindResource("Font.Icon"),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Secondary"),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            left.Children.Add(new TextBlock
            {
                Text = tab.Title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrushes.Get("Text.Heading"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
            inner.Children.Add(left);

            var btn = new Button
            {
                Content = inner,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 4),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                Template = BuildPlainNavButtonTemplate(),
            };
            var captured = tab;
            btn.Click += (_, _) =>
            {
                activeTab = captured;
                if (searchBox.Text.Length > 0) searchBox.Text = "";
                else Render();
            };
            navButtons.Add((tab, btn));
            sidebarStack.Children.Add(btn);
        }

        searchBox.TextChanged += (_, _) => Render();

        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
        if (extraLeftButton is { } extra)
        {
            var extraBtn = new Button
            {
                Content = extra.Label,
                Style = (Style)FindResource("SecondaryButton"),
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 8, 0),
            };
            extraBtn.Click += async (_, _) =>
            {
                extraBtn.IsEnabled = false;
                try { statusText.Text = await extra.Action(); }
                finally { extraBtn.IsEnabled = true; }
            };
            DockPanel.SetDock(extraBtn, Dock.Left);
            footer.Children.Add(extraBtn);
        }

        var openBtn = new Button
        {
            Content = "Open settings.ini",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
        };
        openBtn.Click += (_, _) => onOpenFile(statusText);
        DockPanel.SetDock(openBtn, Dock.Left);
        footer.Children.Add(openBtn);

        var closeBtn = new Button
        {
            Content = "Close",
            Style = (Style)FindResource("SecondaryButton"),
            Padding = new Thickness(16, 7, 16, 7),
            IsCancel = true,
        };
        closeBtn.Click += (_, _) => win.Close();
        DockPanel.SetDock(closeBtn, Dock.Right);
        footer.Children.Add(closeBtn);

        var saveBtn = new Button
        {
            Content = "Save",
            Style = (Style)FindResource("PatriotBlueButton"),
            Padding = new Thickness(20, 7, 20, 7),
            Margin = new Thickness(0, 0, 8, 0),
            IsDefault = true,
        };
        saveBtn.Click += (_, _) => onSave(statusText);
        DockPanel.SetDock(saveBtn, Dock.Right);
        footer.Children.Add(saveBtn);

        var bodyGrid = new Grid();
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(sidebarBorder, 0);
        Grid.SetColumn(contentScroll, 1);
        bodyGrid.Children.Add(sidebarBorder);
        bodyGrid.Children.Add(contentScroll);

        var outer = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(headerDock, 0);
        Grid.SetRow(bodyGrid, 1);
        Grid.SetRow(statusText, 2);
        Grid.SetRow(footer, 3);
        outer.Children.Add(headerDock);
        outer.Children.Add(bodyGrid);
        outer.Children.Add(statusText);
        outer.Children.Add(footer);

        win.Content = outer;
        Render();
        return win;
    }

    private static Border WrapSettingsCard(UIElement child) => new()
    {
        Background = ThemeBrushes.Get("Surface.Field"),
        BorderBrush = ThemeBrushes.Get("Border.Card"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(16, 14, 16, 6),
        Margin = new Thickness(0, 0, 0, 12),
        Child = child,
    };

    private static ControlTemplate BuildPlainNavButtonTemplate()
    {
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrushes.Get("Surface.Hover")));
        template.Triggers.Add(hover);
        return template;
    }

    private SettingsControlRow BuildIniSettingRow(string label, string? description, FrameworkElement control, string searchExtra = "", string? group = null)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        labelStack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = ThemeBrushes.Get("Text.Body"),
            TextWrapping = TextWrapping.Wrap,
        });
        if (!string.IsNullOrWhiteSpace(description))
        {
            labelStack.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 11,
                Foreground = ThemeBrushes.Get("Text.Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 0),
                MaxWidth = 500,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
        }
        Grid.SetColumn(control, 1);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(labelStack);
        row.Children.Add(control);

        return new SettingsControlRow(label, $"{label} {description} {searchExtra} {group}", row, group);
    }

    private ComboBox BuildSettingsCombo(string[] choices, string current, string? tip = null)
    {
        var box = new ComboBox
        {
            Style = (Style)FindResource("ModernComboBox"),
            Width = 225,
            Height = 32,
            Padding = new Thickness(10, 4, 10, 4),
            ToolTip = tip,
        };
        var list = choices.ToList();
        if (!string.IsNullOrWhiteSpace(current)
            && !list.Any(c => string.Equals(c, current, StringComparison.OrdinalIgnoreCase)))
            list.Insert(0, current);

        ComboBoxItem? match = null;
        foreach (var c in list)
        {
            var item = new ComboBoxItem { Content = FormatSettingChoice(c), Tag = c };
            box.Items.Add(item);
            if (match == null && string.Equals(c, current, StringComparison.OrdinalIgnoreCase))
                match = item;
        }
        box.SelectedItem = match ?? (box.Items.Count > 0 ? box.Items[0] : null);
        return box;
    }

    private static string SelectedComboTag(ComboBox box, string fallback = "default") =>
        (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;
}
