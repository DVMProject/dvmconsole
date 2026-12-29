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
*/

using System.IO;
using System.Windows;
using System.Windows.Input;
using Keys = System.Windows.Forms.Keys;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private bool CanChangeCodeplug => !isShuttingDown && !isReadingCodeplug && !isReloadingResources && !editingPttKeybinds;

        // Use bubbling key events so drawing a region and picking a PTT resource get first refusal on Esc.
        private void Console_KeyDown(object sender, KeyEventArgs e)
        {
            if (isShuttingDown || isReloadingResources || editingPttKeybinds || e.IsRepeat)
                return;

            if (e.Key == Key.Escape && Codeplug != null)
            {
                e.Handled = true;
                ReleaseAllPtt_Click(sender, e);
                return;
            }

            if (sender != this || e.KeyboardDevice.Modifiers != ModifierKeys.Control || isReadingCodeplug)
                return;

            // A Ctrl key holding a live PTT is not a shortcut modifier.
            if (IsHoldingPtt(Keys.LControlKey) || IsHoldingPtt(Keys.RControlKey))
                return;

            int tab = e.Key switch
            {
                >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
                >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
                _ => -1
            };
            if (tab >= 0 && tab < resourceTabs.Items.Count)
            {
                resourceTabs.SelectedIndex = tab;
                e.Handled = true;
                return;
            }

            RoutedEventHandler action = e.Key switch
            {
                Key.O => OpenCodeplug_Click,
                Key.R when menuReloadCodeplug.IsEnabled => ReloadCodeplug_Click,
                Key.W when menuCloseCodeplug.IsEnabled => CloseCodeplug_Click,
                Key.G when menuPatchGroups.IsEnabled => PatchGroups_Click,
                Key.T => Toneboard_Click,
                Key.H when btnCallHistory.IsEnabled => CallHist_Click,
                Key.L => DebugLogs_Click,
                _ => null
            };
            if (action != null)
            {
                e.Handled = true;
                action(sender, e);
            }
        }

        private void ReleaseAllPtt_Click(object sender, RoutedEventArgs e)
        {
            ReleaseAllOperatorPttInputs(keepHeldInputs: true);
            patchGroupsWindow.ReleaseAllPtt();
        }

        private async void ReloadCodeplug_Click(object sender, RoutedEventArgs e)
        {
            if (Codeplug?.SourcePath is string path)
                await LoadCodeplug(path);
        }

        private async void CloseCodeplug_Click(object sender, RoutedEventArgs e)
        {
            if (!CanChangeCodeplug || Codeplug == null)
                return;

            await ReloadResourcesAsync((_, _) =>
            {
                ClearCodeplugState();
                GenerateChannelWidgetsCore(new(), new());
                settingsManager.LastCodeplugPath = null;
                settingsManager.SaveSettings();
            });
        }

        private string GetDroppedCodeplug(DragEventArgs e)
        {
            if (!CanChangeCodeplug || !e.AllowedEffects.HasFlag(DragDropEffects.Copy) ||
                e.Data.GetData(DataFormats.FileDrop, false) is not string[] { Length: 1 } files)
                return null;

            string extension = Path.GetExtension(files[0]);
            return string.Equals(extension, ".yml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".yaml", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
        }

        private void Codeplug_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = GetDroppedCodeplug(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Codeplug_Drop(object sender, DragEventArgs e)
        {
            string path = GetDroppedCodeplug(e);
            e.Effects = path != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (path != null)
                await LoadCodeplug(path);
        }
    }
}
