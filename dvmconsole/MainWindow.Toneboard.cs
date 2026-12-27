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

using System.IO;
using System.Windows;

using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private string ToneboardPath => string.IsNullOrWhiteSpace(Codeplug?.SourcePath)
            ? null : Path.GetFullPath(Codeplug.SourcePath);

        private void RefreshToneboard(IEnumerable<SettingsManager.AlertToneConfig> tones = null, string selected = null)
        {
            if (toneboardWindow == null)
                return;

            string path = ToneboardPath;
            var pages = settingsManager.ToneboardPages.Where(page => path != null && page != null &&
                string.Equals(path, page.CodeplugPath, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(page.TabName) && !string.IsNullOrWhiteSpace(page.DisplayName)).ToList();
            toneboardWindow.RefreshTones(tones ?? settingsManager.GetAlertToneConfigs(), pages, path != null, selected);
        }

        private bool IsCurrentPage(ToneboardPage page)
        {
            return !isReloadingResources && !isShuttingDown && ToneboardPath != null &&
                string.Equals(ToneboardPath, page.CodeplugPath, StringComparison.OrdinalIgnoreCase) &&
                settingsManager.ToneboardPages.Contains(page);
        }

        private IEnumerable<ChannelBox> ToneboardResources() => GetPttResourceCards()
            .Where(card => IsAlertToneScheduleTargetEligible(card) && card.ConfiguredChannel != null);

        private void EditToneboardPage(ToneboardPage page)
        {
            if (isShuttingDown || isReloadingResources || ToneboardPath == null || (page != null && !IsCurrentPage(page)))
                return;

            var codeplug = Codeplug;
            var editor = new ToneboardPageWindow(settingsManager, codeplug.Systems,
                ToneboardResources().Select(card => card.ConfiguredChannel), toneboardWindow.TabNames.ToList(),
                toneboardWindow.SelectedTab, page) { Owner = toneboardWindow };
            if (editor.ShowDialog() != true || !ReferenceEquals(codeplug, Codeplug) || isShuttingDown || isReloadingResources)
                return;

            var saved = editor.Page;
            saved.CodeplugPath = ToneboardPath;
            if (page == null)
                settingsManager.ToneboardPages.Add(saved);
            else if (IsCurrentPage(page))
                settingsManager.ToneboardPages[settingsManager.ToneboardPages.IndexOf(page)] = saved;
            else
                return;

            settingsManager.SaveSettings();
            RefreshToneboard(selected: saved.TabName);
        }

        private void RemoveToneboardPage(ToneboardPage page)
        {
            if (MessageBox.Show(toneboardWindow, $"Remove \"{page.DisplayName}\" from the Toneboard?", "Remove page",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes || !IsCurrentPage(page))
                return;

            settingsManager.ToneboardPages.Remove(page);
            settingsManager.SaveSettings();
            RefreshToneboard();
        }

        /// <summary>Resolve the saved destination against the live codeplug. Never fall back to armed groups.</summary>
        private async Task SendToneboardPageAsync(ToneboardPage page)
        {
            void Warn(string message) => MessageBox.Show(message, $"Toneboard - {page.DisplayName}",
                MessageBoxButton.OK, MessageBoxImage.Warning);

            if (!IsCurrentPage(page))
                return;

            try
            {
                var systems = Codeplug.Systems.Where(s => ResourceIdentity.SystemMatches(s.Name, page.SystemName)).ToList();
                if (systems.Count != 1)
                {
                    Warn("The saved system is missing or ambiguous. Right-click the page to edit it.");
                    return;
                }
                if (page.Kind == ToneboardPage.Radio)
                {
                    if (!ToneboardPage.TryParseRadioIds(systems[0], page.Rid, out var ids, out string error))
                    {
                        Warn(error);
                        return;
                    }
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (i > 0)
                        {
                            await System.Windows.Threading.Dispatcher.Yield();
                            if (toneboardWindow == null || !IsCurrentPage(page))
                                return;
                        }
                        var failures = SendPages(systems, ids[i]);
                        if (failures.Count > 0)
                        {
                            Warn($"Stopped at RID {ids[i]} ({i + 1} of {ids.Count}).\n{failures[0]}");
                            return;
                        }
                    }
                    return;
                }

                var matches = ToneboardResources().Where(card => page.Matches(card.ConfiguredChannel)).ToList();
                if (matches.Count != 1)
                {
                    Warn("The saved resource is missing, RX-only or ambiguous. Right-click the page to edit it.");
                    return;
                }
                var channel = matches[0];
                if (!IsTonePresetTargetEligible(channel) || !channel.IsEnabled || channel.PttState || channel.TxStreamId != 0)
                {
                    Warn($"Enable {channel.ChannelName} and make sure it is not transmitting before paging.");
                    return;
                }

                // Clearing page state also opts into armed groups. Fixed pages must do neither.
                if (page.Kind == ToneboardPage.Qcii)
                {
                    var presets = settingsManager.GetTonePresetConfigs().Where(p => p.Id == page.PresetId).ToList();
                    if (presets.Count == 1)
                    {
                        await SendToneStackAsync(presets[0].Steps, matches, "TONE PRESET",
                            clearPageStateAfterSend: false, sendStartSignal: true);
                        return;
                    }
                }
                else if (page.Kind == ToneboardPage.Dtmf)
                {
                    var presets = settingsManager.GetDtmfPresetConfigs().Where(p => p.Id == page.PresetId).ToList();
                    if (presets.Count == 1)
                    {
                        await SendDtmfStackAsync(presets[0].Steps, matches, "DTMF TONE",
                            clearPageStateAfterSend: false, sendStartSignal: true);
                        return;
                    }
                }
                Warn("The saved preset is missing or ambiguous. Right-click the page to edit it.");
            }
            catch (Exception ex)
            {
                Log.StackTrace(ex, false);
                if (!isShuttingDown)
                    Warn("Unable to send the page. Check the Console log for details.");
            }
        }
    }
}
