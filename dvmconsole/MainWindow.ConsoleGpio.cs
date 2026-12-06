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

using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private ConsoleGpioController consoleGpio;
        private DispatcherTimer consoleGpioTimer;
        private long consoleGpioPttDeniedAt;
        private long consoleGpioFneChangedAt;
        private int transmitErrorDialogs;
        private int transmitErrorVersion;
        private readonly Dictionary<ChannelBox, (uint StreamId, ConsoleGpioTrigger Trigger)> gpioToneTransmissions = new();
        private readonly SemaphoreSlim consoleGpioConfiguration = new(1, 1);

        private async void ConsoleGpioSettings_Click(object sender, RoutedEventArgs e)
        {
            ResetConsoleGpioInputs(clearToggle: true);
            ConsoleGpioSettingsWindow window = new(settingsManager.ConsoleGpio, TestConsoleGpioRelayAsync, GetConsoleGpioStatus,
                Codeplug?.Systems, GetConsoleGpioInputStatus)
            {
                Owner = this
            };
            bool saved;
            editingConsoleGpioInputs = true;
            try { saved = window.ShowDialog() == true; }
            finally
            {
                editingConsoleGpioInputs = false;
                ResetConsoleGpioInputs(clearToggle: true);
            }
            if (!saved || isShuttingDown)
                return;

            if (!settingsManager.TrySaveConsoleGpio(window.Result))
            {
                MessageBox.Show(this, "Could not save Console GPIO settings. Check the Console log.",
                    "Console GPIO", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await ConfigureConsoleGpioAsync(testOnStartup: false);
        }

        private async Task ConfigureConsoleGpioAsync(bool testOnStartup)
        {
            ConsoleGpioSettings settings = settingsManager.ConsoleGpio;
            await consoleGpioConfiguration.WaitAsync();
            try
            {
                if (isShuttingDown || settings != settingsManager.ConsoleGpio || consoleGpio?.PortName == settings.PortName)
                    return;

                await StopConsoleGpioAsync();
                if (isShuttingDown || settings.PortName.Length == 0 || settings != settingsManager.ConsoleGpio)
                    return;

                consoleGpio = new ConsoleGpioController(settings.PortName, testOnStartup && settings.TestOnStartup);
                consoleGpioTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100),
                    DispatcherPriority.Background, UpdateConsoleGpio, Dispatcher);
                consoleGpioTimer.Start();
            }
            finally
            {
                consoleGpioConfiguration.Release();
            }
        }

        private async Task StopConsoleGpioAsync()
        {
            ResetConsoleGpioInputs(clearToggle: true);
            consoleGpioTimer?.Stop();
            ConsoleGpioController controller = consoleGpio;
            if (controller == null)
                return;

            try { await controller.StopAsync(); }
            catch (Exception ex) { Log.WriteWarning($"Could not stop Console GPIO on {controller.PortName}: {ex.Message}"); }
            if (ReferenceEquals(consoleGpio, controller))
                consoleGpio = null;
        }

        private async Task TestConsoleGpioRelayAsync(string port, int relay, CancellationToken cancellation)
        {
            await consoleGpioConfiguration.WaitAsync(cancellation);
            try
            {
                ConsoleGpioController controller = consoleGpio;
                if (string.Equals(controller?.PortName, port, StringComparison.OrdinalIgnoreCase))
                    await controller.TestRelayAsync(relay, cancellation);
                else
                    await ConsoleGpioController.TestPortAsync(port, relay, cancellation);
            }
            finally
            {
                consoleGpioConfiguration.Release();
            }
        }

        private string GetConsoleGpioStatus(string port)
        {
            if (port.Length == 0)
                return "Console GPIO is disabled.";
            if (string.Equals(consoleGpio?.PortName, port, StringComparison.OrdinalIgnoreCase))
                return consoleGpio.Status;
            return "Save to enable Console GPIO on this port.";
        }

        private void SignalConsoleGpioPttDenied()
        {
            Interlocked.Exchange(ref consoleGpioPttDeniedAt, Stopwatch.GetTimestamp());
        }

        private void SignalConsoleGpioFneChange()
        {
            Interlocked.Exchange(ref consoleGpioFneChangedAt, Stopwatch.GetTimestamp());
        }

        private void ShowConsoleTransmitError(string message, string title, MessageBoxImage icon = MessageBoxImage.Warning)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => ShowConsoleTransmitError(message, title, icon));
                return;
            }

            ++transmitErrorVersion;
            ++transmitErrorDialogs;
            try
            {
                UpdateConsoleGpio(this, EventArgs.Empty);
                MessageBox.Show(message, title, MessageBoxButton.OK, icon);
            }
            finally
            {
                --transmitErrorDialogs;
                UpdateConsoleGpio(this, EventArgs.Empty);
            }
        }

        private void UpdateConsoleGpio(object sender, EventArgs e)
        {
            ProcessConsoleGpioInputs();
            if (consoleGpio == null)
                return;

            ConsoleGpioSettings settings = settingsManager.ConsoleGpio;
            ConsoleGpioTrigger[] relayTriggers = settings.RelayTriggers;
            if (isShuttingDown || consoleGpio.PortName != settings.PortName ||
                relayTriggers.All(triggers => triggers == ConsoleGpioTrigger.None))
            {
                consoleGpio.UpdateMask(0);
                return;
            }

            ConsoleGpioTrigger dialog = transmitErrorDialogs != 0
                ? ConsoleGpioTrigger.TransmitError : ConsoleGpioTrigger.None;
            ConsoleGpioTrigger active = dialog;
            if (!isReloadingResources)
                active |= GetConsoleGpioActivity();

            byte mask = 0;
            byte dialogMask = 0;
            for (int index = 0; index < relayTriggers.Length; index++)
            {
                if ((relayTriggers[index] & active) != 0)
                    mask |= (byte)(1 << index);
                if ((relayTriggers[index] & dialog) != 0)
                    dialogMask |= (byte)(1 << index);
            }

            consoleGpio.UpdateMask(mask, dialogMask);
        }

        private ConsoleGpioTrigger GetConsoleGpioActivity()
        {
            ConsoleGpioTrigger active = ConsoleGpioTrigger.None;
            long now = Stopwatch.GetTimestamp();
            foreach (ChannelBox channel in GetAllCanvases().SelectMany(canvas => canvas.Children.OfType<ChannelBox>()))
            {
                if (channel.IsLocalPlayback)
                    continue;

                if (channel.IsReceiving && channel.RxStreamId != 0)
                {
                    active |= ConsoleGpioTrigger.Rx;
                    if (channel.IsReceivingEncrypted)
                        active |= ConsoleGpioTrigger.RxSecure;
                }

                uint streamId = channel.TxStreamId;
                if (streamId == 0 || channel.PttTimedOut)
                    continue;

                if (operatorPttTimeouts.TryGetValue(channel, out OperatorPttTimeout session) && session.StreamId == streamId)
                {
                    if (session.IsExpired(now))
                        continue;
                    active |= ConsoleGpioTrigger.PttTx;
                }

                if (gpioToneTransmissions.TryGetValue(channel, out var tone) && tone.StreamId == streamId)
                    active |= tone.Trigger;

                active |= ConsoleGpioTrigger.Tx;
                if (channel.IsTxEncrypted && channel.ConfiguredChannel.HasEncryptionConfig())
                    active |= ConsoleGpioTrigger.TxSecure;
            }

            lock (fneConnectionEntries)
            {
                if (fneConnectionEntries.Values.Any(entry => !entry.IsConnected))
                    active |= ConsoleGpioTrigger.FneDisconnected;
            }

            if (IsConsoleGpioPulseActive(Interlocked.Read(ref consoleGpioPttDeniedAt)))
                active |= ConsoleGpioTrigger.PttDenied;
            if (IsConsoleGpioPulseActive(Interlocked.Read(ref consoleGpioFneChangedAt)))
                active |= ConsoleGpioTrigger.FneConnectionChanged;
            if (callHistoryWindow?.HasUnacknowledgedPages == true)
                active |= ConsoleGpioTrigger.PageReceived;

            return active;
        }

        private static bool IsConsoleGpioPulseActive(long startedAt)
        {
            return startedAt != 0 && Stopwatch.GetElapsedTime(startedAt) < TimeSpan.FromSeconds(1);
        }
    }
}
