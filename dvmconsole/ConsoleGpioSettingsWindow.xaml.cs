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

using System.ComponentModel;
using System.IO;
using System.IO.Ports;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;

namespace dvmconsole
{
    public partial class ConsoleGpioSettingsWindow : Window
    {
        private const string TransmitGroup = "Transmit";
        private const string ReceiveGroup = "Receive";
        private const string SystemGroup = "System";

        private sealed record TriggerChoice(string Group, ConsoleGpioTrigger Trigger, string Label, string Description);

        public sealed class TriggerRow
        {
            private readonly Action changed;
            private bool isSelected;

            internal TriggerRow(string group, ConsoleGpioTrigger trigger, string label, string description, bool selected, Action changed)
            {
                Group = group;
                Trigger = trigger;
                Label = label;
                Description = description;
                isSelected = selected;
                this.changed = changed;
            }

            public string Group { get; }
            public ConsoleGpioTrigger Trigger { get; }
            public string Label { get; }
            public string Description { get; }
            public bool IsSelected
            {
                get => isSelected;
                set
                {
                    if (isSelected == value)
                        return;
                    isSelected = value;
                    changed();
                }
            }
        }

        public sealed class RelayRow : INotifyPropertyChanged
        {
            private readonly TriggerRow[] triggers;

            internal RelayRow(int number, ConsoleGpioTrigger triggers)
            {
                Number = number;
                this.triggers = triggerChoices.Select(choice => new TriggerRow(choice.Group, choice.Trigger, choice.Label, choice.Description,
                    (triggers & choice.Trigger) != 0, () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary))))).ToArray();
                GroupedTriggers = new ListCollectionView(this.triggers);
                GroupedTriggers.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TriggerRow.Group)));
            }

            public int Number { get; }
            public string Label => $"Relay {Number}";
            public string TestLabel => $"Test relay {Number}";
            public ICollectionView GroupedTriggers { get; }
            public string Summary => SelectedTriggers == ConsoleGpioTrigger.None
                ? "Unused"
                : string.Join(", ", triggers.Where(trigger => trigger.IsSelected).Select(trigger => trigger.Label));
            internal ConsoleGpioTrigger SelectedTriggers => triggers.Where(trigger => trigger.IsSelected)
                .Aggregate(ConsoleGpioTrigger.None, (mask, trigger) => mask | trigger.Trigger);

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private sealed record PortChoice(string Name, string Port);
        private static readonly TriggerChoice[] triggerChoices =
        {
            new(TransmitGroup, ConsoleGpioTrigger.Tx, "Any TX", "Any active outbound channel stream, including PTT, tones, and patch forwarding."),
            new(TransmitGroup, ConsoleGpioTrigger.TxSecure, "Secure TX", "An outbound stream using digital encryption."),
            new(TransmitGroup, ConsoleGpioTrigger.PttTx, "PTT TX", "Operator PTT, including multi-select and patch-group PTT."),
            new(TransmitGroup, ConsoleGpioTrigger.AlertToneTx, "Alert Tone TX", "Built-in, custom, or hold tone transmission."),
            new(TransmitGroup, ConsoleGpioTrigger.QciiTx, "QCII TX", "A transmitted QCII tone preset."),
            new(TransmitGroup, ConsoleGpioTrigger.DtmfTx, "DTMF TX", "A transmitted DTMF preset."),
            new(ReceiveGroup, ConsoleGpioTrigger.Rx, "Any RX", "A live incoming channel call."),
            new(ReceiveGroup, ConsoleGpioTrigger.RxSecure, "Secure RX", "A live incoming call using digital encryption."),
            new(ReceiveGroup, ConsoleGpioTrigger.PageReceived, "Page Received", "An incoming page is still unacknowledged in Event History."),
            new(SystemGroup, ConsoleGpioTrigger.TransmitError, "Transmit Error Popup", "On while a Console transmit error or warning popup is open."),
            new(SystemGroup, ConsoleGpioTrigger.PttDenied, "PTT Denied Without Popup", "A one-second pulse when PTT is blocked without a popup."),
            new(SystemGroup, ConsoleGpioTrigger.FneDisconnected, "FNE Disconnected", "On while any configured FNE is stopped or disconnected."),
            new(SystemGroup, ConsoleGpioTrigger.FneConnectionChanged, "FNE Connection Change", "A one-second pulse when an FNE connects or disconnects.")
        };

        private readonly RelayRow[] rows;
        private readonly InputRow[] inputRows;
        private readonly List<Codeplug.System> systems;
        private readonly Func<string, int, CancellationToken, Task> testRelay;
        private readonly CancellationTokenSource closing = new();
        private readonly DispatcherTimer statusTimer;

        internal ConsoleGpioSettingsWindow(ConsoleGpioSettings settings, Func<string, int, CancellationToken, Task> testRelay,
            Func<string, string> getStatus, IEnumerable<Codeplug.System> systems = null, Func<string, string> getInputStatus = null)
        {
            InitializeComponent();

            this.testRelay = testRelay;
            this.systems = systems?.ToList() ?? new();
            settings = ConsoleGpioSettings.Normalize(settings);
            inputRows = settings.Inputs.Select((input, index) => new InputRow(index, input, this.systems)).ToArray();
            InputList.ItemsSource = inputRows;
            rows = settings.RelayTriggers.Select((triggers, index) => new RelayRow(index + 1, triggers)).ToArray();
            RelayList.ItemsSource = rows;
            RelayList.SelectedIndex = 0;
            StartupTestCheckBox.IsChecked = settings.TestOnStartup;
            RefreshPorts(settings.PortName);
            ConnectionText.Text = getStatus(SelectedPort);
            statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
                (_, _) =>
                {
                    ConnectionText.Text = getStatus(SelectedPort);
                    InputStateText.Text = getInputStatus?.Invoke(SelectedPort) ?? "Switch state is unavailable.";
                }, Dispatcher);
            statusTimer.Start();
        }

        internal ConsoleGpioSettings Result { get; private set; }

        private string SelectedPort => (string)PortComboBox.SelectedValue ?? string.Empty;

        private void RefreshPorts(string selectedPort)
        {
            string[] ports;
            try
            {
                ports = SerialPort.GetPortNames().OrderBy(port => port.Length)
                    .ThenBy(port => port, StringComparer.OrdinalIgnoreCase).ToArray();
                StatusText.Text = "Tests pulse one relay at a time.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ports = Array.Empty<string>();
                StatusText.Text = $"Could not list serial ports. {ex.Message}";
            }

            List<PortChoice> choices = new() { new("Disabled", string.Empty) };
            choices.AddRange(ports.Select(port => new PortChoice(port, port)));
            if (selectedPort.Length > 0 && !ports.Contains(selectedPort, StringComparer.OrdinalIgnoreCase))
                choices.Add(new PortChoice($"{selectedPort} (unavailable)", selectedPort));

            PortComboBox.ItemsSource = choices;
            PortComboBox.SelectedValue = selectedPort;
        }

        private void RefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts(SelectedPort);

        private async void TestRelay_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: RelayRow relay })
                return;

            string port = SelectedPort;
            if (port.Length == 0)
            {
                StatusText.Text = "Select a COM port to test a relay.";
                return;
            }

            SettingsPanel.IsEnabled = false;
            SaveButton.IsEnabled = false;
            StatusText.Text = $"Testing relay {relay.Number} on {port}…";
            CancellationToken cancellation = closing.Token;
            try
            {
                await testRelay(port, relay.Number, cancellation);
                if (!cancellation.IsCancellationRequested)
                    StatusText.Text = $"Controller acknowledged relay {relay.Number}. Check its LED or contacts.";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (!cancellation.IsCancellationRequested)
                    StatusText.Text = $"Relay test failed. {ex.Message}";
            }
            finally
            {
                if (!cancellation.IsCancellationRequested)
                {
                    SettingsPanel.IsEnabled = true;
                    SaveButton.IsEnabled = true;
                }
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            foreach (InputRow input in inputRows.Where(row => row.TargetVisibility == Visibility.Visible))
            {
                var targets = input.Target?.AllSystems == true ? systems : systems
                    .Where(system => ResourceIdentity.SystemMatches(system.Name, input.Target?.SystemName)).ToList();
                if (input.Target == null || targets.Count == 0)
                {
                    StatusText.Text = $"{input.Label}: choose an available target system.";
                    return;
                }
                if (input.Action == ConsoleGpioInputAction.SendPage)
                    foreach (Codeplug.System system in targets)
                        if (!DigitalPageWindow.TryValidateRequest(system, input.DestinationRid, out _, out _, out string error))
                        {
                            StatusText.Text = $"{input.Label}: {error}";
                            return;
                        }
            }
            Result = ConsoleGpioSettings.Normalize(new ConsoleGpioSettings
            {
                PortName = SelectedPort,
                TestOnStartup = StartupTestCheckBox.IsChecked == true,
                RelayTriggers = rows.Select(relay => relay.SelectedTriggers).ToArray(),
                Inputs = inputRows.Select(input => input.ToSettings()).ToArray()
            });
            DialogResult = true;
        }

        protected override void OnClosed(EventArgs e)
        {
            statusTimer.Stop();
            closing.Cancel();
            closing.Dispose();
            base.OnClosed(e);
        }
    }
}
