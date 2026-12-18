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
*
*/

using System.Windows;
using System.Windows.Media;

namespace dvmconsole
{
    public partial class RegionFrameWindow : Window
    {
        private static readonly Dictionary<string, Brush> Palette = new()
        {
            ["SkyBlue"] = Brushes.SkyBlue,
            ["Turquoise"] = Brushes.Turquoise,
            ["LightGreen"] = Brushes.LightGreen,
            ["Gold"] = Brushes.Gold,
            ["Orange"] = Brushes.Orange,
            ["Salmon"] = Brushes.Salmon,
            ["Plum"] = Brushes.Plum,
            ["White"] = Brushes.White
        };

        internal static Brush GetBrush(string color) => Palette.GetValueOrDefault(color ?? "") ?? Brushes.SkyBlue;

        public RegionFrameWindow(SettingsManager.RegionFrame frame)
        {
            InitializeComponent();
            NameBox.Text = frame.Label;
            ColorBox.ItemsSource = Palette;
            ColorBox.SelectedValuePath = "Key";
            ColorBox.SelectedValue = Palette.ContainsKey(frame.Color ?? "") ? frame.Color : "SkyBlue";
            SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
            NameBox.TextChanged += (_, _) => SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
            Loaded += (_, _) =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }

        public string RegionName => NameBox.Text.Trim();
        public string RegionColor => (string)ColorBox.SelectedValue;

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
