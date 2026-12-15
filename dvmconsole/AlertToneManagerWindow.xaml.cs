// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

using Microsoft.Win32;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for AlertToneManagerWindow.xaml
    /// </summary>
    public partial class AlertToneManagerWindow : Window
    {
        public sealed class AlertToneManagerItem : INotifyPropertyChanged
        {
            private string displayName;
            private string filePath;
            public List<string> MainTabs { get; set; } = new();
            public List<string> BoardTabs { get; set; } = new();
            public string Id { get; set; } = Guid.NewGuid().ToString("N");

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }

            public string FilePath
            {
                get => filePath;
                set
                {
                    if (filePath == value)
                        return;

                    filePath = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilePath)));
                }
            }

            public string MainSummary => MainTabs.Count == 0 ? "None" : string.Join(", ", MainTabs);
            public string BoardSummary => BoardTabs.Count == 0 ? "None" : string.Join(", ", BoardTabs);

            public void SetTabs(bool board, IEnumerable<string> tabs)
            {
                List<string> names = tabs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (board)
                    BoardTabs = names;
                else
                    MainTabs = names;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(board ? nameof(BoardSummary) : nameof(MainSummary)));
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class AlertToneScheduleManagerItem : INotifyPropertyChanged
        {
            private string displayName;
            private string alertToneId;
            private string targetResourceKey;
            private bool enabled = true;
            private string mode = SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE;
            private DateTime nextRunLocal = DateTime.Now.AddMinutes(5);
            private double repeatMinutes = 60.0;

            public string Id { get; set; } = Guid.NewGuid().ToString("N");

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }

            public string AlertToneId
            {
                get => alertToneId;
                set
                {
                    string normalizedValue = value?.Trim() ?? string.Empty;
                    if (alertToneId == normalizedValue)
                        return;

                    alertToneId = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AlertToneId)));
                }
            }

            public string TargetResourceKey
            {
                get => targetResourceKey;
                set
                {
                    string normalizedValue = value?.Trim() ?? string.Empty;
                    if (targetResourceKey == normalizedValue)
                        return;

                    targetResourceKey = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TargetResourceKey)));
                }
            }

            public bool Enabled
            {
                get => enabled;
                set
                {
                    if (enabled == value)
                        return;

                    enabled = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
                }
            }

            public string Mode
            {
                get => mode;
                set
                {
                    string normalizedValue = SettingsManager.NormalizeAlertToneScheduleMode(value);
                    if (mode == normalizedValue)
                        return;

                    mode = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ModeDisplay)));
                }
            }

            public string ModeDisplay
            {
                get => string.Equals(Mode, SettingsManager.ALERT_TONE_SCHEDULE_MODE_RECURRING, StringComparison.OrdinalIgnoreCase)
                    ? "Recurring"
                    : "Once";
                set => Mode = string.Equals(value, "Recurring", StringComparison.OrdinalIgnoreCase)
                    ? SettingsManager.ALERT_TONE_SCHEDULE_MODE_RECURRING
                    : SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE;
            }

            public DateTime NextRunLocal
            {
                get => nextRunLocal;
                set
                {
                    DateTime normalizedValue = value == default ? DateTime.Now.AddMinutes(5) : DateTime.SpecifyKind(value, DateTimeKind.Local);
                    if (nextRunLocal == normalizedValue)
                        return;

                    nextRunLocal = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunLocal)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunDisplay)));
                }
            }

            public string NextRunDisplay
            {
                get => NextRunLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                set
                {
                    if (!DateTime.TryParseExact(value?.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeLocal, out DateTime parsed))
                        throw new FormatException("Enter a local date and time as yyyy-MM-dd HH:mm (24-hour time).");

                    NextRunLocal = parsed;
                }
            }

            public double RepeatMinutes
            {
                get => repeatMinutes;
                set
                {
                    double normalizedValue = Math.Max(SettingsManager.ALERT_TONE_SCHEDULE_MIN_REPEAT_MINUTES, value);
                    if (Math.Abs(repeatMinutes - normalizedValue) < 0.0001)
                        return;

                    repeatMinutes = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RepeatMinutes)));
                }
            }

            public DateTime? LastRunUtc { get; set; }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class AlertToneTargetItem
        {
            public string Key { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
        }

        public ObservableCollection<AlertToneManagerItem> AlertTones { get; }
        public ObservableCollection<AlertToneScheduleManagerItem> Schedules { get; }
        public List<string> AvailableTabs { get; }
        private readonly List<string> boardTabs = new() { "Alerts", "Recordings", "IMBE" };
        public List<AlertToneTargetItem> TargetResources { get; }
        public List<string> ScheduleModes { get; } = new List<string> { "Once", "Recurring" };
        private readonly Action<IReadOnlyList<AlertToneManagerItem>, IReadOnlyList<AlertToneScheduleManagerItem>> saveCallback;

        public AlertToneManagerWindow(
            IEnumerable<AlertToneManagerItem> alertTones,
            IEnumerable<string> availableTabs,
            IEnumerable<SettingsManager.AlertToneScheduleConfig> schedules,
            IEnumerable<AlertToneTargetItem> targetResources,
            Action<IReadOnlyList<AlertToneManagerItem>, IReadOnlyList<AlertToneScheduleManagerItem>> saveCallback)
        {
            InitializeComponent();
            this.saveCallback = saveCallback;

            AvailableTabs = (availableTabs ?? Enumerable.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (AvailableTabs.Count == 0)
                AvailableTabs.Add("Tab 1");

            AlertTones = new ObservableCollection<AlertToneManagerItem>(
                (alertTones ?? Enumerable.Empty<AlertToneManagerItem>())
                .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(item => new AlertToneManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                    DisplayName = item.DisplayName,
                    FilePath = item.FilePath,
                    MainTabs = item.MainTabs.ToList(),
                    BoardTabs = item.BoardTabs.ToList()
                }));

            boardTabs.AddRange(AlertTones.SelectMany(item => item.BoardTabs).Except(boardTabs, StringComparer.OrdinalIgnoreCase).ToList());

            TargetResources = (targetResources ?? Enumerable.Empty<AlertToneTargetItem>())
                .Where(target => target != null && !string.IsNullOrWhiteSpace(target.Key))
                .OrderBy(target => target.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Schedules = new ObservableCollection<AlertToneScheduleManagerItem>(
                (schedules ?? Enumerable.Empty<SettingsManager.AlertToneScheduleConfig>())
                .OrderBy(schedule => schedule.NextRunLocal)
                .ThenBy(schedule => schedule.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(CreateScheduleManagerItem));

            AlertTones.CollectionChanged += AlertTones_CollectionChanged;
            foreach (AlertToneManagerItem item in AlertTones)
                item.PropertyChanged += AlertToneItem_PropertyChanged;

            Schedules.CollectionChanged += Schedules_CollectionChanged;
            foreach (AlertToneScheduleManagerItem schedule in Schedules)
                schedule.PropertyChanged += AlertToneItem_PropertyChanged;

            DataContext = this;
        }

        private void Tabs_DropDownOpened(object sender, EventArgs e)
        {
            if (sender is not ComboBox selector || selector.DataContext is not AlertToneManagerItem item)
                return;

            bool board = (string)selector.Tag == "Board";
            List<string> selected = board ? item.BoardTabs : item.MainTabs;
            // Include previous codeplug tabs so existing placements can be removed explicitly.
            foreach (string name in (board ? boardTabs : AvailableTabs).Union(selected, StringComparer.OrdinalIgnoreCase))
            {
                var option = new CheckBox
                {
                    Content = new TextBlock { Text = name },
                    Padding = new Thickness(8, 6, 12, 6),
                    IsChecked = selected.Contains(name, StringComparer.OrdinalIgnoreCase)
                };
                option.Click += (_, _) =>
                {
                    var current = board ? item.BoardTabs : item.MainTabs;
                    item.SetTabs(board, option.IsChecked == true ? current.Append(name) :
                        current.Where(tab => !string.Equals(tab, name, StringComparison.OrdinalIgnoreCase)));
                };
                selector.Items.Add(new ComboBoxItem
                {
                    Content = option,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 0, 0, 0)
                });
            }
        }

        private void Tabs_DropDownClosed(object sender, EventArgs e)
        {
            // Keep only the summary when closed. Rebuild choices for the current row on open.
            var selector = (ComboBox)sender;
            selector.SelectedIndex = 0;
            while (selector.Items.Count > 1)
                selector.Items.RemoveAt(selector.Items.Count - 1);
        }

        private void AddBoardTab_Click(object sender, RoutedEventArgs e)
        {
            string name = NewTabName.Text.Trim();
            if (AlertToneGrid.SelectedItem is not AlertToneManagerItem item || name.Length == 0)
            {
                ShowError("Select a tone and enter a toneboard tab name.");
                return;
            }

            string existing = boardTabs.FirstOrDefault(tab => string.Equals(name, tab, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
                boardTabs.Add(name);
            item.SetTabs(true, item.BoardTabs.Append(existing ?? name));
            NewTabName.Clear();
        }

        private void FillTabs_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBox selector || selector.DataContext is not AlertToneManagerItem item)
                return;

            bool board = (string)selector.Tag == "Board";
            var menu = new ContextMenu { PlacementTarget = selector, Placement = PlacementMode.MousePoint };
            foreach (bool up in new[] { true, false })
            {
                var option = new MenuItem { Header = up ? "Fill Up" : "Fill Down" };
                option.Click += (_, _) => FillTabs(item, board, up);
                menu.Items.Add(option);
            }
            menu.IsOpen = true;
            e.Handled = true;
        }

        private void FillTabs(AlertToneManagerItem source, bool board, bool up)
        {
            int index = AlertToneGrid.Items.IndexOf(source);
            if (index < 0)
                return;

            // The grid may be sorted differently from the underlying collection.
            int step = up ? -1 : 1;
            for (int i = index + step; i >= 0 && i < AlertToneGrid.Items.Count; i += step)
                if (AlertToneGrid.Items[i] is AlertToneManagerItem row)
                    row.SetTabs(board, board ? source.BoardTabs : source.MainTabs);
        }

        private void ShowError(string message)
        {
            StatusTextBlock.Foreground = System.Windows.Media.Brushes.IndianRed;
            StatusTextBlock.Text = message;
            StatusTextBlock.Visibility = Visibility.Visible;
        }

        /// <summary>WAV alert tones and raw P25 tone captures (.imbe), together and separately.</summary>
        private const string ALERT_TONE_FILE_FILTER =
            "Alert Tones (*.wav;*.imbe)|*.wav;*.imbe|WAV Files (*.wav)|*.wav|Raw P25 Captures (*.imbe)|*.imbe|All Files (*.*)|*.*";

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            HideStatus();

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = ALERT_TONE_FILE_FILTER,
                Title = "Select Alert Tone(s)",
                Multiselect = true
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            AlertToneManagerItem lastAddedItem = null;
            int addedCount = 0;
            HashSet<string> existingPaths = new HashSet<string>(
                AlertTones
                    .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
                    .Select(item => item.FilePath),
                StringComparer.OrdinalIgnoreCase);

            foreach (string alertFilePath in openFileDialog.FileNames.Where(path => !string.IsNullOrWhiteSpace(path)))
            {
                if (!existingPaths.Add(alertFilePath))
                    continue;

                AlertToneManagerItem item = new AlertToneManagerItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    DisplayName = Path.GetFileNameWithoutExtension(alertFilePath),
                    FilePath = alertFilePath,
                    MainTabs = new List<string> { AvailableTabs[0] }
                };

                AlertTones.Add(item);
                lastAddedItem = item;
                addedCount++;
            }

            if (lastAddedItem != null)
            {
                AlertToneGrid.SelectedItem = lastAddedItem;
                AlertToneGrid.ScrollIntoView(lastAddedItem);
            }

            if (addedCount > 1)
            {
                StatusTextBlock.Text = $"Added {addedCount} alert tones.";
                StatusTextBlock.Visibility = Visibility.Visible;
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (AlertToneGrid.SelectedItem is not AlertToneManagerItem item)
                return;

            HideStatus();

            MessageBoxResult result = MessageBox.Show(
                $"Delete alert tone '{item.DisplayName}'?",
                "Delete Alert Tone",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            AlertTones.Remove(item);
        }

        private void AddSchedule_Click(object sender, RoutedEventArgs e)
        {
            HideStatus();

            if (AlertTones.Count == 0)
            {
                MessageBox.Show("Add a custom alert tone before scheduling an announcement.", "Timed Announcements", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (TargetResources.Count == 0)
            {
                MessageBox.Show("Load a codeplug with at least one TX-capable resource before scheduling an announcement.", "Timed Announcements", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            AlertToneManagerItem selectedTone = AlertToneGrid.SelectedItem as AlertToneManagerItem ?? AlertTones.First();
            AlertToneTargetItem firstTarget = TargetResources.First();
            AlertToneScheduleManagerItem item = new AlertToneScheduleManagerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = $"{selectedTone.DisplayName} announcement",
                AlertToneId = selectedTone.Id,
                TargetResourceKey = firstTarget.Key,
                Enabled = true,
                Mode = SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE,
                NextRunLocal = RoundToNextMinute(DateTime.Now.AddMinutes(5)),
                RepeatMinutes = 60.0
            };

            Schedules.Add(item);
            ScheduleGrid.SelectedItem = item;
            ScheduleGrid.ScrollIntoView(item);
        }

        private void DeleteSchedule_Click(object sender, RoutedEventArgs e)
        {
            if (ScheduleGrid.SelectedItem is not AlertToneScheduleManagerItem item)
                return;

            HideStatus();

            MessageBoxResult result = MessageBox.Show(
                $"Delete timed announcement '{item.DisplayName}'?",
                "Delete Timed Announcement",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            Schedules.Remove(item);
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not AlertToneManagerItem item)
                return;

            HideStatus();

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = ALERT_TONE_FILE_FILTER,
                Title = "Select Alert Tone"
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            item.FilePath = openFileDialog.FileName;
            if (string.IsNullOrWhiteSpace(item.DisplayName))
                item.DisplayName = Path.GetFileNameWithoutExtension(item.FilePath);
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            HideStatus();
            if (!CommitGridEdits())
            {
                ShowError("Changes not saved. Correct the highlighted field; Next Run must be yyyy-MM-dd HH:mm (24-hour time).");
                return;
            }

            AlertToneManagerItem missing = AlertTones.FirstOrDefault(item => item.MainTabs.Count == 0 && item.BoardTabs.Count == 0);
            if (missing != null)
            {
                TonesTab.IsSelected = true;
                AlertToneGrid.SelectedItem = missing;
                AlertToneGrid.ScrollIntoView(missing);
                ShowError("Changes not saved. Choose at least one main or toneboard tab for the selected tone.");
                return;
            }

            List<AlertToneManagerItem> sanitizedItems = AlertTones
                .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
                .Select(item => new AlertToneManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                    DisplayName = string.IsNullOrWhiteSpace(item.DisplayName)
                        ? Path.GetFileNameWithoutExtension(item.FilePath)
                        : item.DisplayName.Trim(),
                    FilePath = item.FilePath.Trim(),
                    MainTabs = item.MainTabs.ToList(),
                    BoardTabs = item.BoardTabs.ToList()
                })
                .ToList();

            HashSet<string> validAlertToneIds = new HashSet<string>(
                sanitizedItems.Select(item => item.Id),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> validTargetKeys = new HashSet<string>(
                TargetResources.Select(target => target.Key),
                StringComparer.OrdinalIgnoreCase);

            List<AlertToneScheduleManagerItem> sanitizedSchedules = Schedules
                .Where(schedule => schedule != null &&
                                   validAlertToneIds.Contains(schedule.AlertToneId) &&
                                   validTargetKeys.Contains(schedule.TargetResourceKey))
                .Select(schedule => new AlertToneScheduleManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(schedule.Id) ? Guid.NewGuid().ToString("N") : schedule.Id,
                    DisplayName = string.IsNullOrWhiteSpace(schedule.DisplayName) ? "Timed Announcement" : schedule.DisplayName.Trim(),
                    AlertToneId = schedule.AlertToneId,
                    TargetResourceKey = schedule.TargetResourceKey,
                    Enabled = schedule.Enabled,
                    Mode = schedule.Mode,
                    NextRunLocal = schedule.NextRunLocal,
                    RepeatMinutes = schedule.RepeatMinutes,
                    LastRunUtc = schedule.LastRunUtc
                })
                .ToList();

            saveCallback?.Invoke(sanitizedItems, sanitizedSchedules);

            // Reflect merged runtime progress so another save does not look like an explicit rearm.
            foreach (AlertToneScheduleManagerItem saved in sanitizedSchedules)
            {
                AlertToneScheduleManagerItem item = Schedules.FirstOrDefault(schedule => schedule.Id == saved.Id);
                if (item == null)
                    continue;
                item.Enabled = saved.Enabled;
                item.NextRunLocal = saved.NextRunLocal;
                item.LastRunUtc = saved.LastRunUtc;
            }

            StatusTextBlock.Text = "Changes saved.";
            StatusTextBlock.Visibility = Visibility.Visible;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void AlertTones_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (AlertToneManagerItem item in e.OldItems.OfType<AlertToneManagerItem>())
                    item.PropertyChanged -= AlertToneItem_PropertyChanged;
            }

            if (e.NewItems != null)
            {
                foreach (AlertToneManagerItem item in e.NewItems.OfType<AlertToneManagerItem>())
                    item.PropertyChanged += AlertToneItem_PropertyChanged;
            }
        }

        private void Schedules_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (AlertToneScheduleManagerItem item in e.OldItems.OfType<AlertToneScheduleManagerItem>())
                    item.PropertyChanged -= AlertToneItem_PropertyChanged;
            }

            if (e.NewItems != null)
            {
                foreach (AlertToneScheduleManagerItem item in e.NewItems.OfType<AlertToneScheduleManagerItem>())
                    item.PropertyChanged += AlertToneItem_PropertyChanged;
            }

            HideStatus();
        }

        private static AlertToneScheduleManagerItem CreateScheduleManagerItem(SettingsManager.AlertToneScheduleConfig config)
        {
            return new AlertToneScheduleManagerItem
            {
                Id = string.IsNullOrWhiteSpace(config?.Id) ? Guid.NewGuid().ToString("N") : config.Id,
                DisplayName = string.IsNullOrWhiteSpace(config?.DisplayName) ? "Timed Announcement" : config.DisplayName,
                AlertToneId = config?.AlertToneId ?? string.Empty,
                TargetResourceKey = config?.TargetResourceKey ?? string.Empty,
                Enabled = config?.Enabled ?? true,
                Mode = config?.Mode ?? SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE,
                NextRunLocal = config?.NextRunLocal ?? RoundToNextMinute(DateTime.Now.AddMinutes(5)),
                RepeatMinutes = config?.RepeatMinutes ?? 60.0,
                LastRunUtc = config?.LastRunUtc
            };
        }

        private bool CommitGridEdits()
        {
            // A failed edit must not save the previous value behind an invalid entry.
            return AlertToneGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   AlertToneGrid.CommitEdit(DataGridEditingUnit.Row, true) &&
                   ScheduleGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private static DateTime RoundToNextMinute(DateTime value)
        {
            DateTime withoutSeconds = new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Local);
            return withoutSeconds < value ? withoutSeconds.AddMinutes(1) : withoutSeconds;
        }

        private void AlertToneItem_PropertyChanged(object sender, PropertyChangedEventArgs e) => HideStatus();

        private void HideStatus()
        {
            StatusTextBlock.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(46, 125, 50));
            StatusTextBlock.Text = string.Empty;
            StatusTextBlock.Visibility = Visibility.Collapsed;
        }
    }
}
