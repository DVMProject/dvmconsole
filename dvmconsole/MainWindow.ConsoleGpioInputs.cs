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
*/

using System.Diagnostics;
using System.Windows;
using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private readonly ConsoleGpioInputTracker gpioInputTracker = new();
        private readonly ConsoleGpioActionCooldown gpioActionCooldown = new();
        private readonly object[] gpioPttOwners = Enumerable.Range(0, ConsoleGpioSettings.InputCount).Select(_ => new object()).ToArray();
        private readonly Dictionary<int, List<ChannelBox>> gpioPttTargets = new();
        private readonly HashSet<int> gpioMomentaryMuteInputs = new();
        private readonly HashSet<int> gpioBusyInputs = new();
        private long gpioInputSession;
        private long gpioInputSequence;
        private long gpioInputNotBefore;
        private int gpioInputVersion;
        private bool gpioRxMuteToggled;
        private bool processingGpioInputs;
        private bool editingConsoleGpioInputs;
        private bool gpioReconnectInProgress;
        private ConsoleGpioSettings gpioInputSettings;

        /// <summary>Consumes fresh polls on the Dispatcher. Held switches never re-key after a reset.</summary>
        private void ProcessConsoleGpioInputs()
        {
            if (processingGpioInputs)
                return;
            processingGpioInputs = true;
            try
            {
                ConsoleGpioController controller = consoleGpio;
                ConsoleGpioInputReport latest = controller?.LatestInputs;
                bool changedSettings = !ReferenceEquals(gpioInputSettings, settingsManager.ConsoleGpio);
                gpioInputSettings = settingsManager.ConsoleGpio;
                if (latest == null || Stopwatch.GetElapsedTime(latest.Timestamp) > TimeSpan.FromSeconds(1) ||
                    isShuttingDown || isReloadingResources || editingPttKeybinds || editingConsoleGpioInputs ||
                    transmitErrorDialogs != 0 || !IsEnabled || changedSettings)
                {
                    ResetConsoleGpioInputs(clearToggle: latest == null || changedSettings || isShuttingDown || isReloadingResources);
                    if (controller != null)
                        while (controller.TryReadInputs(out _)) { }
                    return;
                }

                while (controller.TryReadInputs(out ConsoleGpioInputReport report))
                {
                    if (report.Timestamp <= gpioInputNotBefore)
                        continue;
                    if (Stopwatch.GetElapsedTime(report.Timestamp) > TimeSpan.FromMilliseconds(500))
                    {
                        ResetConsoleGpioInputs();
                        continue;
                    }
                    if (report.Session != gpioInputSession || report.Sequence != gpioInputSequence + 1)
                        ResetConsoleGpioInputs(discardQueued: false);
                    gpioInputSession = report.Session;
                    gpioInputSequence = report.Sequence;
                    var edges = gpioInputTracker.Update(report.Mask);
                    for (int input = 0; input < ConsoleGpioSettings.InputCount; input++)
                    {
                        if ((edges.Released & (1 << input)) != 0)
                            ReleaseConsoleGpioInput(input);
                        if ((edges.Pressed & (1 << input)) != 0)
                            StartConsoleGpioInput(input);
                    }
                }
            }
            catch (Exception ex)
            {
                ResetConsoleGpioInputs(clearToggle: true);
                Log.WriteWarning($"Console GPIO input failed: {ex.Message}");
            }
            finally
            {
                processingGpioInputs = false;
            }
        }

        private void ResetConsoleGpioInputs(bool clearToggle = false, bool discardQueued = true)
        {
            ++gpioInputVersion;
            if (discardQueued)
                gpioInputNotBefore = Stopwatch.GetTimestamp();
            gpioInputTracker.Reset();
            gpioInputSession = gpioInputSequence = 0;
            foreach (int input in gpioPttTargets.Keys.ToArray())
                ReleaseConsoleGpioInput(input);
            gpioMomentaryMuteInputs.Clear();
            if (clearToggle)
                gpioRxMuteToggled = false;
            UpdateConsoleGpioRxMute();
        }

        private void ReleaseConsoleGpioInput(int input)
        {
            if (gpioPttTargets.Remove(input, out List<ChannelBox> targets))
                foreach (ChannelBox target in targets)
                {
                    try { target.SetPttInput(gpioPttOwners[input], false); }
                    catch (Exception ex) { Log.WriteWarning($"Console GPIO PTT release failed: {ex.Message}"); }
                }
            if (gpioMomentaryMuteInputs.Remove(input))
                UpdateConsoleGpioRxMute();
            RefreshGlobalPttIndicator();
        }

        private void StartConsoleGpioInput(int input)
        {
            ConsoleGpioInputSettings assignment = settingsManager.ConsoleGpio.Inputs.ElementAtOrDefault(input);
            if (assignment == null || assignment.Action == ConsoleGpioInputAction.Disabled || gpioBusyInputs.Contains(input))
                return;
            if (assignment.Action == ConsoleGpioInputAction.ReconnectFne && gpioReconnectInProgress)
                return;
            // Rejected edges are discarded, never deferred until the cooldown expires.
            if (!gpioActionCooldown.TryAccept(assignment.Action, Stopwatch.GetTimestamp()))
                return;

            if (assignment.Action >= ConsoleGpioInputAction.Ptt1 && assignment.Action <= ConsoleGpioInputAction.Ptt5)
            {
                int slot = (int)assignment.Action;
                List<ChannelBox> targets;
                if (slot == 1)
                    targets = ResolvePrimaryPttTargets();
                else
                {
                    PttKeyBinding binding = fixedPttBindings.FirstOrDefault(item => item.Slot == slot);
                    ChannelBox target = binding == null ? null : GetPttResourceCards()
                        .FirstOrDefault(card => card.IsSelected && binding.Matches(card.ConfiguredChannel));
                    targets = target == null ? new() : new() { target };
                }

                // Independent ownership preserves mouse/key requests and ignores toggle-PTT mode.
                var started = new List<ChannelBox>();
                gpioPttTargets[input] = started;
                int version = gpioInputVersion;
                foreach (ChannelBox target in targets)
                {
                    bool accepted = target.SetPttInput(gpioPttOwners[input], true);
                    if (version != gpioInputVersion)
                    {
                        target.SetPttInput(gpioPttOwners[input], false);
                        break;
                    }
                    if (accepted)
                        started.Add(target);
                }
                RefreshGlobalPttIndicator();
                return;
            }

            switch (assignment.Action)
            {
                case ConsoleGpioInputAction.AcknowledgePages:
                    callHistoryWindow?.ClearPageAlerts();
                    break;
                case ConsoleGpioInputAction.ToggleRxMute:
                    gpioRxMuteToggled = !gpioRxMuteToggled;
                    UpdateConsoleGpioRxMute();
                    break;
                case ConsoleGpioInputAction.MomentaryRxMute:
                    gpioMomentaryMuteInputs.Add(input);
                    UpdateConsoleGpioRxMute();
                    break;
                case ConsoleGpioInputAction.CancelTones:
                    lock (toneTransmitSync)
                    {
                        foreach (CancellationTokenSource cancel in activeToneTransmitCancels.Values.ToArray())
                            cancel.Cancel();
                        CancelAllPendingAlertToneSendsLocked();
                    }
                    break;
                case ConsoleGpioInputAction.SendPage:
                    SendPages(ResolveConsoleGpioSystems(assignment), assignment.DestinationRid);
                    break;
                case ConsoleGpioInputAction.ReconnectFne:
                    _ = ReconnectConsoleGpioSystemsAsync(input, assignment);
                    break;
            }
        }

        private List<Codeplug.System> ResolveConsoleGpioSystems(ConsoleGpioInputSettings assignment)
        {
            return Codeplug?.Systems?.Where(system => assignment.AllSystems ||
                ResourceIdentity.SystemMatches(system.Name, assignment.SystemName)).ToList() ?? new();
        }

        private async Task ReconnectConsoleGpioSystemsAsync(int input, ConsoleGpioInputSettings assignment)
        {
            if (!gpioBusyInputs.Add(input))
                return;
            gpioReconnectInProgress = true;
            int version = gpioInputVersion;
            try
            {
                foreach (Codeplug.System system in ResolveConsoleGpioSystems(assignment))
                {
                    if (version != gpioInputVersion || isShuttingDown || isReloadingResources)
                        break;
                    FneConnectionEntry entry = GetFneConnectionEntry(system.Name);
                    if (IsCurrentFneConnectionEntry(entry) && !entry.IsBusy)
                        await RunFneConnectionOperationAsync(entry, FneConnectionOperation.Restart, showError: false);
                }
            }
            catch (Exception ex) { Log.WriteWarning($"Console GPIO reconnect failed: {ex.Message}"); }
            finally
            {
                gpioReconnectInProgress = false;
                gpioBusyInputs.Remove(input);
            }
        }

        private void UpdateConsoleGpioRxMute()
        {
            bool muted = gpioRxMuteToggled || gpioMomentaryMuteInputs.Count > 0;
            audioManager?.SetLocalReceiveMuted(muted);
            if (menuClearGpioMute != null)
                menuClearGpioMute.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ClearConsoleGpioMute_Click(object sender, RoutedEventArgs e)
        {
            gpioRxMuteToggled = false;
            gpioMomentaryMuteInputs.Clear();
            UpdateConsoleGpioRxMute();
        }

        private string GetConsoleGpioInputStatus(string port)
        {
            ConsoleGpioInputReport report = consoleGpio?.PortName == port ? consoleGpio.LatestInputs : null;
            if (report == null || Stopwatch.GetElapsedTime(report.Timestamp) > TimeSpan.FromSeconds(1))
                return "Switch inputs unavailable. Requires Console GPIO v2 firmware. Input actions are suspended while this window is open.";
            return string.Join("   ", Enumerable.Range(0, ConsoleGpioSettings.InputCount)
                .Select(index => $"A{index}: {((report.Mask & (1 << index)) != 0 ? "pressed" : "released")}")) +
                "\nInput actions are suspended here. Release switches after closing this window before using them.";
        }
    }
}
