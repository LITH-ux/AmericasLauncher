// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AmericasLauncher.Services;
using Runner = AmericasLauncher.Services.SharedSaves.Runner;
using Slot = AmericasLauncher.Services.SaveBackupStore.SharedSlot;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _choosingSharedSaves;
    private bool _updatingSharedSwitch;

    // UI Automation changes IsChecked without raising Click. Ignore only the updates
    // we make to show the committed state, so mouse, keyboard and automation agree.
    private void ShowSharedSwitch(bool? enabled)
    {
        _updatingSharedSwitch = true;
        try { SharedSavesToggle.IsChecked = enabled; }
        finally { _updatingSharedSwitch = false; }
    }

    private async void SharedSavesToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSharedSwitch) return;
        bool enable = SharedSavesToggle.IsChecked == true;
        ShowSharedSwitch(!enable);
        if (_choosingSharedSaves || _switchingSaves) return;
        string? warning = null;
        _choosingSharedSaves = true;
        try
        {
            RefreshSharedSaveFolder();
            await Task.Yield(); // Let the input event finish before opening a modal dialog.
            if (!SharedSavesToggle.IsVisible) return;
            if (SaveRestoreBlockedByGameOrBusy())
            {
                LocBox.Show("Close the game and wait for save or folder operations to finish first.", "Shared saves",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (enable)
            {
                var status = await GetSharedSavesAsync();
                if (!SharedSavesToggle.IsVisible || status.Enabled || status.NeedsRecovery) return;
                if (ChooseSharedRunners(status) is not { } choice) return;
                await SetSharedSavesEnabledAsync(true, choice.Runners, choice.Start, choice.ReplaceShared);
            }
            else
            {
                // Turning off must also work after a partial switch or with unreadable slots.
                if (_sharedSaves.Read() is not { Enabled: true } group) return;
                string prompt = Localizer.T("Restore each runner’s original saves? Shared progress will stay in this folder.")
                    + "\n\n" + string.Join(", ", group.Runners.Select(r => r.Name)) + "\n\n" + _sharedSaves.DataFolder(group);
                if (LocBox.Show(prompt, "Shared saves", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                await SetSharedSavesEnabledAsync(false);
            }
        }
        catch (Exception ex) { warning = ex.Message; }
        finally
        {
            _choosingSharedSaves = false;
            RefreshSharedSaveFolder();
            UpdateAutoSaveButtons();
            if (SaveBackupView.IsVisible) await RefreshSaveBackupPageAsync();
        }
        if (warning != null) LocBox.Show(warning, "Shared saves", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void SharedFolderView_Click(object sender, RoutedEventArgs e)
    {
        if (_choosingSharedSaves || _switchingSaves) return;
        _choosingSharedSaves = true;
        try
        {
            RefreshSharedSaveFolder();
            var status = await GetSharedSavesAsync(scanPersonal: false);
            if (!SaveFoldersPanel.IsVisible || status.StartedFrom == null) return;
            ShowSharedSlots(status.Slots, status.Folder, status);
        }
        catch (Exception ex) { LocBox.Show(ex.Message, "Shared saves", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            _choosingSharedSaves = false;
            RefreshSharedSaveFolder();
        }
    }

    private (List<Runner> Runners, Runner? Start, bool ReplaceShared)? ChooseSharedRunners(SharedSaves.Status status)
    {
        bool first = status.StartedFrom == null;
        var win = SharedDialog("Shared saves");
        var body = new StackPanel();
        var apply = SharedDialogButton(first ? "Turn on" : "Resume", primary: true);
        var cancel = SharedDialogButton("Cancel");
        var rows = new List<(SharedSaves.Choice Choice, CheckBox Member, RadioButton Start, TextBlock Details)>();
        var heading = CardTitle(first ? "Choose runners" : "Resume shared saves");
        heading.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(heading);

        var sharedLatest = status.Slots.MaxBy(s => s.Save.SavedAtUtc);
        var sharedTime = sharedLatest?.Save.SavedAtUtc;
        var runnerTimes = status.Runners
            .Where(c => c.Problem == null && c.Personal?.Slots.Count > 0)
            .Select(c => (Choice: c, Latest: c.Personal!.Slots.MaxBy(s => s.SavedAtUtc)!))
            .ToList();
        var newestRunner = runnerTimes.MaxBy(x => x.Latest.SavedAtUtc);
        var newestTime = new[] { sharedTime, newestRunner.Choice != null ? newestRunner.Latest.SavedAtUtc : (DateTime?)null }
            .Where(t => t != null).Select(t => t!.Value).DefaultIfEmpty().Max();
        bool runnerIsNewer = !first && newestRunner.Choice != null
            && (sharedTime == null || newestRunner.Latest.SavedAtUtc > sharedTime.Value);

        RadioButton? resumeMode = null;
        RadioButton? replaceMode = null;
        TextBlock? replaceNote = null;

        if (!first)
        {
            var sharedHeader = new DockPanel();
            if (sharedTime != null && sharedTime.Value == newestTime && !runnerIsNewer)
            {
                var badge = NewestBadge();
                DockPanel.SetDock(badge, Dock.Right);
                sharedHeader.Children.Add(badge);
            }
            sharedHeader.Children.Add(Txt("Current shared save", 13, "Text.Heading"));
            var sharedContent = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
            sharedContent.Children.Add(sharedHeader);
            var sharedDetails = Txt(sharedLatest != null ? SlotDetails(sharedLatest) : "No readable saves", 12, "Text.Secondary");
            sharedDetails.Margin = new Thickness(0, 4, 0, 2);
            sharedContent.Children.Add(sharedDetails);
            sharedContent.Children.Add(SharedPath(status.Folder));
            var sharedCard = Card(sharedContent, 7);
            if (sharedTime != null && sharedTime.Value == newestTime && !runnerIsNewer)
                sharedCard.BorderBrush = Themed("Accent.Light");
            body.Children.Add(sharedCard);

            if (runnerIsNewer)
            {
                var warn = Txt(
                    string.Format(Localizer.T("{0} has a newer save ({1}) than the shared folder."),
                        newestRunner.Choice!.Runner.Name,
                        newestRunner.Latest.SavedAtUtc.ToLocalTime().ToString("g")),
                    12, "Status.Attention");
                warn.FontWeight = FontWeights.SemiBold;
                warn.Margin = new Thickness(0, 2, 0, 8);
                body.Children.Add(warn);
            }

            resumeMode = new RadioButton
            {
                Content = Localizer.T("Resume shared progress"),
                GroupName = "SharedResumeMode",
                IsChecked = true,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 4)
            };
            replaceMode = new RadioButton
            {
                Content = Localizer.T("Start from another runner"),
                GroupName = "SharedResumeMode",
                IsChecked = false,
                FontWeight = FontWeights.SemiBold,
                IsEnabled = runnerTimes.Count > 0,
                Margin = new Thickness(0, 0, 0, 4)
            };
            replaceNote = Txt("The current shared save will be backed up before it is replaced.", 12, "Text.Muted");
            replaceNote.Margin = new Thickness(24, 0, 0, 6);
            replaceNote.Visibility = Visibility.Collapsed;
            body.Children.Add(resumeMode);
            body.Children.Add(replaceMode);
            body.Children.Add(replaceNote);
        }

        body.Children.Add(Txt(first
            ? "Choose at least two runners for the same game. All saves from the starting runner will be copied."
            : "Choose at least two runners. Progress made while sharing was off stays separate."));
        body.Children.Add(Txt("Use compatible save versions. The launcher does not merge or convert saves.", 12, "Status.Attention"));
        if (!status.CanEnable)
            body.Children.Add(Txt("Start two runners for the same game and save in at least one of them.", 13, "Status.Attention"));

        foreach (var choice in status.Runners)
        {
            var runner = choice.Runner;
            var latestSlot = choice.Personal?.Slots.MaxBy(s => s.SavedAtUtc);
            bool isNewest = choice.Problem == null && latestSlot != null && latestSlot.SavedAtUtc == newestTime && (first || runnerIsNewer || sharedTime == null || latestSlot.SavedAtUtc >= sharedTime.Value);
            var member = new CheckBox
            {
                Content = new TextBlock { Text = runner.Name, Tag = "ProperName", FlowDirection = FlowDirection.LeftToRight },
                Tag = runner.Id,
                FontWeight = FontWeights.SemiBold,
                IsChecked = !first && choice.PreviouslyIncluded && choice.Problem == null
            };
            var start = new RadioButton
            {
                Content = "Start here", GroupName = "SharedStart", Tag = runner.Id,
                Visibility = first && choice.Personal?.HasSaves == true ? Visibility.Visible : Visibility.Collapsed,
            };
            AutomationProperties.SetAutomationId(member, "SharedMember-" + runner.Id);
            AutomationProperties.SetName(member, runner.Name);
            AutomationProperties.SetAutomationId(start, "SharedStart-" + runner.Id);
            AutomationProperties.SetName(start, Localizer.T("Start here") + " · " + runner.Name);
            var line = new DockPanel();
            DockPanel.SetDock(start, Dock.Right);
            line.Children.Add(start);
            if (isNewest)
            {
                var badge = NewestBadge();
                DockPanel.SetDock(badge, Dock.Right);
                line.Children.Add(badge);
            }
            line.Children.Add(member);
            var details = Txt("", 12);
            details.Margin = new Thickness(26, 5, 0, 3);
            var path = SharedPath(runner.Folder);
            path.Margin = new Thickness(26, 0, 0, 0);
            var content = new StackPanel { Margin = new Thickness(14, 11, 14, 11) };
            content.Children.Add(line);
            content.Children.Add(details);
            content.Children.Add(path);
            var card = Card(content, 7);
            if (isNewest) card.BorderBrush = Themed("Accent.Light");
            body.Children.Add(card);
            rows.Add((choice, member, start, details));

            start.Checked += (_, _) =>
            {
                if (member.IsChecked == true) UpdateSelection();
                else member.IsChecked = true;
            };
            member.Checked += (_, _) => UpdateSelection();
            member.Unchecked += (_, _) => { start.IsChecked = false; UpdateSelection(); };
        }

        if (first)
        {
            body.Children.Add(Txt("Shared save folder", 13, "Text.Heading"));
            body.Children.Add(SharedPath(status.Folder));
        }

        bool IsReplacing() => !first && replaceMode?.IsChecked == true;

        void UpdateSelection()
        {
            bool replacing = IsReplacing();
            bool needStart = first || replacing;
            if (replaceNote != null)
                replaceNote.Visibility = replacing ? Visibility.Visible : Visibility.Collapsed;
            apply.Content = Localizer.T(first ? "Turn on" : replacing ? "Backup & turn on" : "Resume");

            var selected = rows.Where(r => r.Member.IsChecked == true).ToList();
            var title = status.Title ?? selected.FirstOrDefault().Choice?.Runner.Title;
            foreach (var (choice, member, start, details) in rows)
            {
                var problem = choice.Problem;
                if (problem == null && title != null && !string.Equals(choice.Runner.Title, title, StringComparison.OrdinalIgnoreCase))
                    problem = "Different game title.";
                member.IsEnabled = start.IsEnabled = problem == null;
                start.Visibility = needStart && choice.Personal?.HasSaves == true ? Visibility.Visible : Visibility.Collapsed;
                if (!needStart) start.IsChecked = false;
                details.Text = problem != null ? Localizer.T(problem)
                    : choice.Personal?.Slots.MaxBy(s => s.SavedAtUtc) is { } slot ? SaveDetails(slot)
                    : Localizer.T("No readable saves");
                details.FlowDirection = Localizer.RightToLeft && (problem != null || choice.Personal?.HasSaves != true)
                    ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                details.Foreground = Themed(problem != null ? "Status.Attention" : "Text.Secondary");
            }
            apply.IsEnabled = selected.Count >= 2 && (!needStart || selected.Any(r => r.Start.IsChecked == true));
        }

        if (resumeMode != null && replaceMode != null)
        {
            resumeMode.Checked += (_, _) => UpdateSelection();
            replaceMode.Checked += (_, _) => UpdateSelection();
        }

        UpdateSelection();
        apply.Click += (_, _) => win.DialogResult = true;
        win.Content = DialogLayout(SharedScroll(body), cancel, apply);
        if (win.ShowDialog() != true) return null;
        var chosen = rows.Where(r => r.Member.IsChecked == true).Select(r => r.Choice.Runner).ToList();
        return (chosen, rows.SingleOrDefault(r => r.Start.IsChecked == true).Choice?.Runner, IsReplacing());
    }

    private static Border NewestBadge() => new()
    {
        Background = Themed("Status.SuccessSurface"),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1, 6, 1),
        Margin = new Thickness(8, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = Localizer.T("Newest"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = Themed("Status.Success")
        }
    };

    private static string SaveDetails(SaveScanner.SaveSlot save)
    {
        var title = string.IsNullOrWhiteSpace(save.Title) ? save.Container : save.Title;
        return $"{title} · {SaveScanner.FormatProgress(save.Progress)} · v{save.Version} · {save.SavedAtUtc.ToLocalTime():g}";
    }

    private static string SlotDetails(Slot slot) =>
        (slot.WrittenBy?.Name ?? Localizer.T("Unknown runner")) + " · " + SaveDetails(slot.Save);

    private void ShowSharedSlots(IReadOnlyList<Slot> slots, string source, SharedSaves.Status? live = null)
    {
        var win = SharedDialog("View saves");
        var body = new StackPanel();
        body.Children.Add(CardTitle(live == null ? "Shared save backups" : "Shared saves"));
        body.Children.Add(SharedPath(source));
        if (live?.NeedsRecovery == true)
        {
            foreach (var member in live.Runners.Where(r => r.Included && r.Problem != null))
            {
                body.Children.Add(Txt(member.Runner.Name + " · " + Localizer.T(member.Problem!), 13, "Status.Attention"));
                body.Children.Add(SharedPath(member.Runner.Folder));
            }
        }
        if (slots.Count == 0) body.Children.Add(Txt("No readable saves"));
        foreach (var slot in slots.Where(s => s?.Save != null).OrderByDescending(s => s.Save.SavedAtUtc))
        {
            var contents = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
            var label = Txt(slot.WrittenBy == null ? Localizer.T("Unknown runner")
                : string.Format(Localizer.T("Last saved by {0}"), slot.WrittenBy.Name), 14, "Text.Heading");
            label.Tag = "ProperName";
            label.FontWeight = FontWeights.SemiBold;
            contents.Children.Add(label);
            var details = Txt(SaveDetails(slot.Save));
            details.FlowDirection = FlowDirection.LeftToRight;
            contents.Children.Add(details);
            // The same container name can occur under several user profiles.
            string? header = slot.Save.Identity?.Split('|')[0];
            contents.Children.Add(SharedPath(Path.GetDirectoryName(Path.GetDirectoryName(header)) ?? slot.Save.Container));
            body.Children.Add(Card(contents, 7));
        }
        win.Content = DialogLayout(SharedScroll(body), SharedDialogButton("Close"));
        win.ShowDialog();
    }

    private Window SharedDialog(string title)
    {
        var win = NewDialog(title, Math.Min(620, SystemParameters.WorkArea.Width), Math.Min(570, SystemParameters.WorkArea.Height));
        win.MinWidth = 440;
        win.MinHeight = 260;
        return win;
    }

    private Button SharedDialogButton(string text, bool primary = false) => new()
    {
        Content = text, Style = (Style)FindResource(primary ? "PatriotRedButton" : "SecondaryButton"),
        IsCancel = !primary, Padding = new Thickness(20, 8, 20, 8), Margin = new Thickness(8, 0, 0, 0)
    };

    private static TextBlock SharedPath(string path) => new()
    {
        Text = path, FlowDirection = FlowDirection.LeftToRight, Tag = "ProperName",
        TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Themed("Text.Muted"),
        Margin = new Thickness(0, 4, 0, 10)
    };

    private static ScrollViewer SharedScroll(StackPanel body) => new()
    {
        Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 10, 0)
    };
}
