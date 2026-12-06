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
using System.IO;
using System.IO.Ports;
using System.Threading.Channels;

using Newtonsoft.Json;

namespace dvmconsole
{
    [Flags]
    public enum ConsoleGpioTrigger
    {
        None = 0,
        Tx = 1 << 0,
        TxSecure = 1 << 1,
        PttTx = 1 << 2,
        AlertToneTx = 1 << 3,
        QciiTx = 1 << 4,
        DtmfTx = 1 << 5,
        Rx = 1 << 6,
        RxSecure = 1 << 7,
        PageReceived = 1 << 8,
        TransmitError = 1 << 9,
        PttDenied = 1 << 10,
        FneDisconnected = 1 << 11,
        FneConnectionChanged = 1 << 12
    }

    /// <summary>Per-profile relay triggers and six optional switch-input actions.</summary>
    public sealed class ConsoleGpioSettings
    {
        public const int RelayCount = 8;
        public const int InputCount = 6;
        private static readonly ConsoleGpioTrigger supportedTriggers =
            Enum.GetValues<ConsoleGpioTrigger>().Aggregate((all, trigger) => all | trigger);

        public string PortName { get; set; } = string.Empty;
        public bool TestOnStartup { get; set; }
        public ConsoleGpioTrigger[] RelayTriggers { get; set; }
        public ConsoleGpioInputSettings[] Inputs { get; set; }

        // Earlier profiles stored one numeric function per relay.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int[] Assignments { get; set; }

        internal static ConsoleGpioSettings Normalize(ConsoleGpioSettings settings)
        {
            ConsoleGpioSettings result = new()
            {
                RelayTriggers = new ConsoleGpioTrigger[RelayCount],
                Inputs = Enumerable.Range(0, InputCount).Select(_ => new ConsoleGpioInputSettings()).ToArray()
            };
            if (settings == null)
                return result;

            string port = settings.PortName?.Trim().ToUpperInvariant() ?? string.Empty;
            if (port.StartsWith("COM", StringComparison.Ordinal) &&
                ushort.TryParse(port.AsSpan(3), System.Globalization.NumberStyles.None, null, out ushort number) && number > 0)
                result.PortName = $"COM{number}";

            result.TestOnStartup = settings.TestOnStartup;
            if (settings.Inputs != null)
                for (int index = 0; index < Math.Min(InputCount, settings.Inputs.Length); index++)
                    result.Inputs[index] = ConsoleGpioInputSettings.Normalize(settings.Inputs[index]);
            if (settings.RelayTriggers != null)
            {
                for (int index = 0; index < Math.Min(RelayCount, settings.RelayTriggers.Length); index++)
                    result.RelayTriggers[index] = settings.RelayTriggers[index] & supportedTriggers;
            }
            else if (settings.Assignments != null)
            {
                for (int index = 0; index < Math.Min(RelayCount, settings.Assignments.Length); index++)
                {
                    result.RelayTriggers[index] = settings.Assignments[index] switch
                    {
                        1 => ConsoleGpioTrigger.Tx,
                        2 => ConsoleGpioTrigger.TxSecure,
                        3 => ConsoleGpioTrigger.Rx,
                        4 => ConsoleGpioTrigger.RxSecure,
                        5 => ConsoleGpioTrigger.PageReceived,
                        6 => ConsoleGpioTrigger.TransmitError | ConsoleGpioTrigger.PttDenied,
                        7 => ConsoleGpioTrigger.FneDisconnected,
                        _ => ConsoleGpioTrigger.None
                    };
                }
            }

            return result;
        }
    }

    /// <summary>Owns serial I/O off the Dispatcher and queues sequenced switch-input polls.</summary>
    internal sealed class ConsoleGpioController
    {
        private const int ReadTimeoutMs = 600;
        private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(2);

        private sealed record RelayTest(int Relay, CancellationToken Cancellation, TaskCompletionSource Completion);
        private sealed record OutputSnapshot(byte Mask, byte DialogMask, long UpdatedAt);

        private readonly CancellationTokenSource stopping = new();
        private readonly Channel<RelayTest> tests = Channel.CreateUnbounded<RelayTest>(new UnboundedChannelOptions { SingleReader = true });
        private readonly Task worker;
        private volatile OutputSnapshot desired = new(0, 0, Stopwatch.GetTimestamp());
        private volatile string status;
        private bool startupTestPending;
        private int stopRequested;
        private readonly Channel<ConsoleGpioInputReport> inputs = Channel.CreateBounded<ConsoleGpioInputReport>(
            new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleWriter = true, SingleReader = true });
        private volatile ConsoleGpioInputReport latestInputs;
        private long inputSession;
        private long inputSequence;

        internal string PortName { get; }
        internal string Status => status;
        internal ConsoleGpioInputReport LatestInputs => latestInputs;
        internal bool TryReadInputs(out ConsoleGpioInputReport report) => inputs.Reader.TryRead(out report);

        internal ConsoleGpioController(string portName, bool testOnStartup)
        {
            PortName = portName;
            status = $"Connecting to {PortName}…";
            startupTestPending = testOnStartup;
            worker = Task.Run(() => RunAsync(stopping.Token));
        }

        internal void UpdateMask(byte mask, byte dialogMask = 0)
        {
            desired = new OutputSnapshot(mask, dialogMask, Stopwatch.GetTimestamp());
        }

        internal Task TestRelayAsync(int relay, CancellationToken cancellation)
        {
            if (relay < 1 || relay > ConsoleGpioSettings.RelayCount)
                throw new ArgumentOutOfRangeException(nameof(relay));

            TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!tests.Writer.TryWrite(new RelayTest(relay, cancellation, completion)))
                return Task.FromException(new IOException("The Console GPIO connection is closing."));

            return completion.Task.WaitAsync(cancellation);
        }

        internal async Task StopAsync()
        {
            if (Interlocked.Exchange(ref stopRequested, 1) != 0)
            {
                await worker.ConfigureAwait(false);
                return;
            }

            tests.Writer.TryComplete();
            latestInputs = null;
            stopping.Cancel();
            try { await worker.ConfigureAwait(false); }
            finally { stopping.Dispose(); }
        }

        private async Task RunAsync(CancellationToken cancellation)
        {
            string lastError = null;
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    try
                    {
                        using SerialPort port = CreatePort(PortName);
                        bool supportsInputs = await OpenAsync(port, cancellation).ConfigureAwait(false);
                        ++inputSession;
                        inputSequence = 0;
                        lastError = null;
                        try
                        {
                            if (startupTestPending)
                            {
                                startupTestPending = false;
                                status = $"Running startup test on {PortName}…";
                                for (int relay = 1; relay <= ConsoleGpioSettings.RelayCount; relay++)
                                    await PulseAsync(port, relay, cancellation).ConfigureAwait(false);
                                Log.WriteLine($"Console GPIO startup test completed on {PortName}.");
                            }

                            status = supportsInputs ? $"Connected to {PortName} - six switch inputs available" :
                                $"Connected to {PortName} - relay-only firmware; update firmware for switch inputs";
                            await RunConnectedAsync(port, supportsInputs, cancellation).ConfigureAwait(false);
                        }
                        finally
                        {
                            latestInputs = null;
                            TryClearOutputs(port);
                        }
                    }
                    catch (Exception ex) when (IsPortError(ex))
                    {
                        status = $"{PortName}: {ex.Message}";
                        if (lastError != ex.Message)
                        {
                            Log.WriteWarning($"Console GPIO {status}");
                            lastError = ex.Message;
                        }
                        FailPendingTests(ex);
                    }

                    await Task.Delay(TimeSpan.FromSeconds(2), cancellation).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // The owner is closing or switching ports.
            }
            finally
            {
                latestInputs = null;
                tests.Writer.TryComplete();
                FailPendingTests(new IOException("The Console GPIO connection closed."));
            }
        }

        private async Task RunConnectedAsync(SerialPort port, bool supportsInputs, CancellationToken cancellation)
        {
            int sentMask = -1;
            long sentAt = 0;
            while (!cancellation.IsCancellationRequested)
            {
                if (tests.Reader.TryRead(out RelayTest test))
                {
                    latestInputs = null;
                    ++inputSession;
                    inputSequence = 0;
                    if (test.Cancellation.IsCancellationRequested)
                    {
                        test.Completion.TrySetCanceled(test.Cancellation);
                        continue;
                    }

                    try
                    {
                        using CancellationTokenSource pulseCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation, test.Cancellation);
                        await PulseAsync(port, test.Relay, pulseCancellation.Token).ConfigureAwait(false);
                        test.Completion.TrySetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        test.Completion.TrySetCanceled();
                    }
                    catch (Exception ex)
                    {
                        test.Completion.TrySetException(ex);
                        throw;
                    }
                    sentMask = -1;
                }

                cancellation.ThrowIfCancellationRequested();
                OutputSnapshot snapshot = desired;
                // A native modal dialog can suspend the regular Dispatcher snapshots.
                byte mask = Stopwatch.GetElapsedTime(snapshot.UpdatedAt) < SnapshotTimeout ? snapshot.Mask : snapshot.DialogMask;
                if (mask != sentMask || Stopwatch.GetElapsedTime(sentAt) >= HeartbeatInterval)
                {
                    WriteMask(port, mask);
                    sentMask = mask;
                    sentAt = Stopwatch.GetTimestamp();
                }

                if (supportsInputs)
                {
                    port.WriteLine("INPUTS");
                    byte inputMask = ConsoleGpioInputProtocol.ParseInputs(port.ReadLine().TrimEnd('\r'));
                    ConsoleGpioInputReport report = new(inputSession, ++inputSequence, inputMask, Stopwatch.GetTimestamp());
                    latestInputs = report;
                    inputs.Writer.TryWrite(report);
                }

                await Task.Delay(50, cancellation).ConfigureAwait(false);
            }
        }

        private void FailPendingTests(Exception error)
        {
            while (tests.Reader.TryRead(out RelayTest test))
            {
                if (test.Cancellation.IsCancellationRequested)
                    test.Completion.TrySetCanceled(test.Cancellation);
                else
                    test.Completion.TrySetException(error);
            }
        }

        internal static Task TestPortAsync(string portName, int relay, CancellationToken cancellation)
        {
            return Task.Run(async () =>
            {
                using SerialPort port = CreatePort(portName);
                await OpenAsync(port, cancellation).ConfigureAwait(false);
                await PulseAsync(port, relay, cancellation).ConfigureAwait(false);
            }, cancellation);
        }

        private static SerialPort CreatePort(string portName)
        {
            return new SerialPort(portName, 115200)
            {
                DtrEnable = true,
                ReadTimeout = ReadTimeoutMs,
                WriteTimeout = ReadTimeoutMs
            };
        }

        private static async Task<bool> OpenAsync(SerialPort port, CancellationToken cancellation)
        {
            port.Open();
            // Opening an Uno resets it into the bootloader.
            await Task.Delay(1800, cancellation).ConfigureAwait(false);
            port.DiscardInBuffer();
            port.WriteLine("HELLO");
            return ConsoleGpioInputProtocol.SupportsInputs(port.ReadLine().TrimEnd('\r'));
        }

        private static async Task PulseAsync(SerialPort port, int relay, CancellationToken cancellation)
        {
            try
            {
                // Leave a gap for the previous relay contacts to release.
                WriteMask(port, 0);
                await Task.Delay(100, cancellation).ConfigureAwait(false);
                WriteMask(port, (byte)(1 << (relay - 1)));
                await Task.Delay(350, cancellation).ConfigureAwait(false);
            }
            finally
            {
                WriteMask(port, 0);
            }
        }

        private static void WriteMask(SerialPort port, byte mask)
        {
            port.WriteLine($"MASK {mask:X2}");
            if (port.ReadLine().TrimEnd('\r') != $"STATE {mask:X2}")
                throw new IOException("The controller did not confirm the relay outputs.");
        }

        private static bool IsPortError(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException or ArgumentException;

        private static void TryClearOutputs(SerialPort port)
        {
            try { WriteMask(port, 0); }
            catch (Exception ex) when (IsPortError(ex))
            {
                // The firmware clears its outputs if the port has dropped.
            }
        }
    }
}
