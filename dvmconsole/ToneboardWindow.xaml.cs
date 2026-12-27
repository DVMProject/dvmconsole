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
    /// <summary>Non-modal view of custom tones and pages. MainWindow owns all transmit state.</summary>
    public partial class ToneboardWindow : Window
    {
        private readonly Action<AlertTone> sendTone;
        private readonly List<(FrameworkElement Chip, string Text)> chips = new();
        internal event Action<ToneboardPage> EditPage;
        internal event Action<ToneboardPage> RemovePage;
        internal event Func<ToneboardPage, Task> SendPage;
        internal string SelectedTab => (BoardTabs.SelectedItem as TabItem)?.Tag as string;
        internal IEnumerable<string> TabNames => BoardTabs.Items.Cast<TabItem>().Select(tab => (string)tab.Tag);

        public ToneboardWindow(Action<AlertTone> sendTone, RoutedEventHandler manageTones)
        {
            InitializeComponent();
            this.sendTone = sendTone;
            ManageButton.Click += manageTones;
            AddPageButton.Click += (_, _) => EditPage?.Invoke(null);
        }

        /// <summary>Rebuild the board after settings changes without losing the selected group.</summary>
        internal void RefreshTones(IEnumerable<SettingsManager.AlertToneConfig> tones, IReadOnlyList<ToneboardPage> pages,
            bool canAddPage, string selected = null)
        {
            if (selected != null)
                Filter.Clear();
            selected ??= SelectedTab;
            AddPageButton.IsEnabled = canAddPage;
            BoardTabs.Items.Clear();
            chips.Clear();

            var groups = tones.SelectMany(tone => tone.ToneboardTabs.Select(name => (name, tone)))
                .ToLookup(entry => entry.name, StringComparer.OrdinalIgnoreCase);
            var byTab = pages.ToLookup(page => page.TabName, StringComparer.OrdinalIgnoreCase);
            var tabs = groups.Select(g => g.Key).Union(byTab.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
            foreach (string name in tabs.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
            {
                var panel = new WrapPanel();
                foreach (var entry in groups[name].OrderBy(entry => entry.tone.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    var tone = entry.tone;
                    var chip = new AlertTone(tone.Id, tone.FilePath, tone.DisplayName) { Margin = new Thickness(3) };
                    chip.OnAlertTone += sendTone;
                    panel.Children.Add(chip);
                    chips.Add((chip, chip.AlertFileName));
                }
                foreach (var page in byTab[name].OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    var button = CreatePageButton(page);
                    panel.Children.Add(button);
                    chips.Add((button, $"{page.DisplayName} {page.Kind} {page.Target}"));
                }

                var tab = new TabItem
                {
                    Header = new TextBlock { Text = name },
                    Tag = name,
                    Content = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = panel
                    }
                };
                BoardTabs.Items.Add(tab);
                if (name.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    BoardTabs.SelectedItem = tab;
            }

            if (BoardTabs.SelectedIndex < 0 && BoardTabs.Items.Count > 0)
                BoardTabs.SelectedIndex = 0;
            EmptyMessage.Visibility = chips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private AlertTone CreatePageButton(ToneboardPage page)
        {
            var button = new AlertTone(page)
            {
                Margin = new Thickness(3),
                ContextMenu = new ContextMenu()
            };
            var edit = new MenuItem { Header = "Edit page..." };
            var remove = new MenuItem { Header = "Remove page" };
            edit.Click += (_, _) => EditPage?.Invoke(page);
            remove.Click += (_, _) => RemovePage?.Invoke(page);
            button.ContextMenu.Items.Add(edit);
            button.ContextMenu.Items.Add(remove);
            button.OnAlertTone += async _ =>
            {
                if (SendPage == null)
                    return;

                button.IsEnabled = false;
                try { await SendPage(page); }
                finally { button.IsEnabled = true; }
            };
            return button;
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            string text = Filter.Text.Trim();
            foreach (var (chip, label) in chips)
                chip.Visibility = label.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
