// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2025 Caleb, K4PHP
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*   
*
*/

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace dvmconsole.Controls
{
    /// <summary>
    /// 
    /// </summary>
    public partial class AlertTone : UserControl
    {
        public static readonly DependencyProperty AlertFileNameProperty =
            DependencyProperty.Register("AlertFileName", typeof(string), typeof(AlertTone), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty IsP25CaptureProperty =
            DependencyProperty.Register("IsP25Capture", typeof(bool), typeof(AlertTone), new PropertyMetadata(false));

        /*
        ** Properties
        */

        /// <summary>
        /// 
        /// </summary>
        public string AlertFileName
        {
            get => (string)GetValue(AlertFileNameProperty);
            set => SetValue(AlertFileNameProperty, value);
        }

        /// <summary>
        /// Whether the tone is a raw P25 capture (.imbe); the widget is then blue with a square-wave mark.
        /// </summary>
        public bool IsP25Capture
        {
            get => (bool)GetValue(IsP25CaptureProperty);
            private set => SetValue(IsP25CaptureProperty, value);
        }

        /// <summary>
        /// 
        /// </summary>
        public string AlertToneId { get; set; }

        /// <summary>Saved placement key, even when shown on a fallback resource tab.</summary>
        public string PlacementTab { get; set; } = string.Empty;

        /// <summary>
        /// 
        /// </summary>
        public string AlertFilePath { get; set; }

        /*
        ** Events
        */

        public event Action<AlertTone> OnAlertTone;

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="AlertTone"/> class.
        /// </summary>
        /// <param name="alertToneId"></param>
        /// <param name="alertFilePath"></param>
        /// <param name="displayName"></param>
        public AlertTone(string alertToneId, string alertFilePath, string displayName = null)
        {
            InitializeComponent();
            AlertToneId = alertToneId;
            AlertFilePath = alertFilePath;
            IsP25Capture = P25CapturedTone.IsCaptureFile(alertFilePath);
            AlertFileName = string.IsNullOrWhiteSpace(displayName)
                ? System.IO.Path.GetFileNameWithoutExtension(alertFilePath)
                : displayName;
        }

        /// <summary>Toneboard pages use the same send control as file tones, but have no audio file.</summary>
        internal AlertTone(ToneboardPage page)
        {
            InitializeComponent();
            AlertFileName = page.DisplayName;
            Card.Background = Brushes.Goldenrod;
            CardContent.ToolTip = $"Send {page.Kind}: {page.DisplayName}\n{page.Target}\nRight-click to edit or remove.";
            PageType.Text = page.Kind;
            PageType.Visibility = Visibility.Visible;
            if (page.Kind == ToneboardPage.Radio)
            {
                ActionIcon.Template = (ControlTemplate)FindResource("ConsoleIcon.Page");
                int count = page.Rid?.Split(',').Length ?? 0;
                if (count > 1)
                    PageType.Text = $"RID ({count})";
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void PlayAlert_Click(object sender, RoutedEventArgs e)
        {
            OnAlertTone.Invoke(this);
        }
    } // public partial class AlertTone : UserControl
} // namespace dvmconsole.Controls
