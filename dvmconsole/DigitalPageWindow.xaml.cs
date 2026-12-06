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
*
*/

using System.Globalization;
using System.Windows;

using fnecore.P25;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for DigitalPageWindow.xaml.
    /// </summary>
    public partial class DigitalPageWindow : Window
    {
        /// <summary>
        /// Destination ID.
        /// </summary>
        public string DstId = string.Empty;
        /// <summary>
        /// System.
        /// </summary>
        public Codeplug.System RadioSystem = null;

        /// <summary>
        /// Explicit targets confirmed by Send. Subscriber control commands remain single-system.
        /// </summary>
        public IReadOnlyList<Codeplug.System> SelectedSystems { get; private set; } = Array.Empty<Codeplug.System>();

        private readonly List<Codeplug.System> systems;

        private sealed class SystemSelection
        {
            public string Name { get; init; }
            public Codeplug.System System { get; init; }
            public bool AllSystems { get; init; }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DigitalPageWindow"/> class.
        /// </summary>
        /// <param name="systems">Systems from the current codeplug.</param>
        /// <param name="allowAllSystems">Allow explicit broadcast selection for pages only.</param>
        public DigitalPageWindow(List<Codeplug.System> systems, bool allowAllSystems = false)
        {
            InitializeComponent();

            this.systems = systems?.Where(system => system != null).ToList() ?? new List<Codeplug.System>();
            var selections = this.systems.Select(system => new SystemSelection { Name = system.Name, System = system }).ToList();
            if (allowAllSystems && selections.Count > 0)
                selections.Add(new SystemSelection { Name = "All Systems", AllSystems = true });
            SystemCombo.DisplayMemberPath = "Name";
            SystemCombo.ItemsSource = selections;
            SystemCombo.SelectedIndex = 0;
        }

        /// <summary>
        /// Resolves by selection identity, never by display name or shared RID.
        /// </summary>
        internal IReadOnlyList<Codeplug.System> GetSelectedSystems()
        {
            if (SystemCombo.SelectedItem is not SystemSelection selection)
                return Array.Empty<Codeplug.System>();
            return selection.AllSystems ? systems.ToArray() : new[] { selection.System };
        }

        /** WPF Events */

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SendButton_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<Codeplug.System> selected = GetSelectedSystems();
            DstId = DstIdText.Text.Trim();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select a radio system first.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            foreach (Codeplug.System system in selected)
            {
                if (!TryValidateRequest(system, DstId, out _, out _, out string error))
                {
                    MessageBox.Show($"{system.Name}: {error}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            SelectedSystems = selected;
            RadioSystem = selected.Count == 1 ? selected[0] : null;
            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Validates the selected system and decimal IDs before building a 24-bit P25 command.
        /// </summary>
        internal static bool TryValidateRequest(Codeplug.System system, string destination,
            out uint sourceId, out uint destinationId, out string error)
        {
            sourceId = destinationId = 0;
            error = null;
            if (system == null || string.IsNullOrWhiteSpace(system.Name))
                error = "Select a radio system first.";
            else if (!uint.TryParse(destination?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out destinationId) ||
                     destinationId == 0 || destinationId > P25Defines.WUID_ALL)
                error = "Enter a decimal destination radio ID from 1 to 16777215.";
            else if (!uint.TryParse(system.Rid?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out sourceId) ||
                     sourceId == 0 || sourceId > P25Defines.WUID_ALL)
                error = "The selected system needs a decimal source radio ID from 1 to 16777215.";
            return error == null;
        }
    } // public partial class DigitalPageWindow : Window
} // namespace dvmconsole
