// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

using System.Windows;
using System.Windows.Controls;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>Non-modal view of custom tones. MainWindow owns all transmit state.</summary>
    public partial class ToneboardWindow : Window
    {
        private readonly Action<AlertTone> sendTone;
        private readonly List<AlertTone> chips = new();

        public ToneboardWindow(Action<AlertTone> sendTone, RoutedEventHandler manageTones)
        {
            InitializeComponent();
            this.sendTone = sendTone;
            ManageButton.Click += manageTones;
        }

        /// <summary>Rebuild the board after settings changes without losing the selected group.</summary>
        public void RefreshTones(IEnumerable<SettingsManager.AlertToneConfig> tones)
        {
            string selected = (BoardTabs.SelectedItem as TabItem)?.Tag as string;
            BoardTabs.Items.Clear();
            chips.Clear();

            var groups = tones.SelectMany(tone => tone.ToneboardTabs.Select(name => (name, tone)))
                .GroupBy(entry => entry.name, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase);
            foreach (var group in groups)
            {
                var panel = new WrapPanel();
                foreach (var entry in group.OrderBy(entry => entry.tone.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    var tone = entry.tone;
                    var chip = new AlertTone(tone.Id, tone.FilePath, tone.DisplayName) { Margin = new Thickness(3) };
                    chip.OnAlertTone += sendTone;
                    panel.Children.Add(chip);
                    chips.Add(chip);
                }

                var tab = new TabItem
                {
                    Header = new TextBlock { Text = group.Key },
                    Tag = group.Key,
                    Content = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = panel
                    }
                };
                BoardTabs.Items.Add(tab);
                if (group.Key.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    BoardTabs.SelectedItem = tab;
            }

            if (BoardTabs.SelectedIndex < 0 && BoardTabs.Items.Count > 0)
                BoardTabs.SelectedIndex = 0;
            EmptyMessage.Visibility = chips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            string text = Filter.Text.Trim();
            foreach (AlertTone chip in chips)
                chip.Visibility = chip.AlertFileName.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
