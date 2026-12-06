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

using System.Globalization;
using System.Diagnostics;
using System.IO;

namespace dvmconsole
{
    public enum ConsoleGpioInputAction
    {
        Disabled,
        Ptt1,
        Ptt2,
        Ptt3,
        Ptt4,
        Ptt5,
        AcknowledgePages,
        ReconnectFne,
        SendPage,
        ToggleRxMute,
        MomentaryRxMute,
        CancelTones
    }

    /// <summary>One normally open switch, with explicit targets for network actions.</summary>
    public sealed class ConsoleGpioInputSettings
    {
        public string Name { get; set; } = string.Empty;
        public ConsoleGpioInputAction Action { get; set; }
        public string SystemName { get; set; } = string.Empty;
        public bool AllSystems { get; set; }
        public string DestinationRid { get; set; } = string.Empty;

        internal static ConsoleGpioInputSettings Normalize(ConsoleGpioInputSettings input)
        {
            if (input == null)
                return new();
            return new()
            {
                Name = input.Name?.Trim() ?? string.Empty,
                Action = Enum.IsDefined(input.Action) ? input.Action : ConsoleGpioInputAction.Disabled,
                SystemName = input.SystemName?.Trim() ?? string.Empty,
                AllSystems = input.AllSystems,
                DestinationRid = input.DestinationRid?.Trim() ?? string.Empty
            };
        }
    }

    /// <summary>A sequenced input poll. Gaps or stale polls must never replay a press.</summary>
    internal sealed record ConsoleGpioInputReport(long Session, long Sequence, byte Mask, long Timestamp);

    /// <summary>Re-arms each switch only after it is observed released in the current session.</summary>
    internal sealed class ConsoleGpioInputTracker
    {
        private bool initialized;
        private byte previous;
        private byte armed;

        internal void Reset()
        {
            initialized = false;
            previous = armed = 0;
        }

        internal (byte Pressed, byte Released) Update(byte mask)
        {
            mask &= 0x3F;
            if (!initialized)
            {
                initialized = true;
                previous = mask;
                armed = (byte)(~mask & 0x3F);
                return (0, 0);
            }

            byte pressed = (byte)(mask & ~previous & armed);
            byte released = (byte)(previous & ~mask);
            armed |= (byte)(~mask & 0x3F);
            previous = mask;
            return (pressed, released);
        }
    }

    /// <summary>One-shot rate limits are shared by action across pins and survive input re-arming.</summary>
    internal sealed class ConsoleGpioActionCooldown
    {
        private readonly Dictionary<ConsoleGpioInputAction, long> lastAccepted = new();
        private static readonly TimeSpan interval = TimeSpan.FromSeconds(5);

        internal bool TryAccept(ConsoleGpioInputAction action, long timestamp)
        {
            if (action == ConsoleGpioInputAction.Disabled || !Enum.IsDefined(action))
                return false;
            if ((action >= ConsoleGpioInputAction.Ptt1 && action <= ConsoleGpioInputAction.Ptt5) ||
                action == ConsoleGpioInputAction.MomentaryRxMute)
                return true;
            if (lastAccepted.TryGetValue(action, out long previous) &&
                Stopwatch.GetElapsedTime(previous, timestamp) < interval)
                return false;

            lastAccepted[action] = timestamp;
            return true;
        }
    }

    internal static class ConsoleGpioInputProtocol
    {
        internal static bool SupportsInputs(string identity) => identity switch
        {
            "CONSOLE-GPIO 1 8" => false,
            "CONSOLE-GPIO 2 8 6" => true,
            _ => throw new IOException("The device did not identify itself as supported Console GPIO firmware.")
        };

        internal static byte ParseInputs(string response)
        {
            if (response.Length != 9 || !response.StartsWith("INPUTS ", StringComparison.Ordinal) ||
                !byte.TryParse(response.AsSpan(7), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte mask) || mask > 0x3F)
                throw new IOException("The controller returned an invalid switch input state.");
            return mask;
        }
    }
}
