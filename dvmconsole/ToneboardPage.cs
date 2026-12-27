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

using System.Globalization;

namespace dvmconsole
{
    /// <summary>A fixed page destination. Tone presets are referenced by ID, not copied.</summary>
    public sealed class ToneboardPage
    {
        public const string Qcii = "QCII";
        public const string Dtmf = "DTMF";
        public const string Radio = "RID";

        public string CodeplugPath { get; set; }
        public string TabName { get; set; }
        public string DisplayName { get; set; }
        public string Kind { get; set; }
        public string SystemName { get; set; }
        /// <summary>One decimal RID or a comma-separated group on the same system.</summary>
        public string Rid { get; set; }
        public string PresetId { get; set; }
        public string Tgid { get; set; }
        public Codeplug.ChannelMode? Mode { get; set; }
        public int Timeslot { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        public string Target => Kind == Radio ? $"{SystemName} / RID {Rid}"
            : $"{SystemName} / TG {Tgid} / {Mode}" + (Mode == Codeplug.ChannelMode.DMR ? $" TS{Timeslot}" : "");

        /// <summary>Validate the entire group before sending anything. Keep the first occurrence of each RID.</summary>
        internal static bool TryParseRadioIds(Codeplug.System system, string text, out List<string> ids, out string error)
        {
            ids = new List<string>();
            var seen = new HashSet<uint>();
            string[] entries = (text ?? string.Empty).Split(',');
            for (int i = 0; i < entries.Length; i++)
            {
                if (!DigitalPageWindow.TryValidateRequest(system, entries[i], out _, out uint id, out error))
                {
                    error = $"Entry {i + 1}: {error}";
                    ids.Clear();
                    return false;
                }
                if (seen.Add(id))
                    ids.Add(id.ToString(CultureInfo.InvariantCulture));
            }
            error = null;
            return true;
        }

        internal bool Matches(Codeplug.Channel channel)
        {
            return channel != null && !string.IsNullOrWhiteSpace(SystemName) && !string.IsNullOrWhiteSpace(Tgid) &&
                ResourceIdentity.SystemMatches(SystemName, channel.System) && Tgid == channel.Tgid &&
                Mode == channel.GetChannelMode() && (Mode != Codeplug.ChannelMode.DMR || Timeslot == Math.Max(1, channel.Slot));
        }
    }
}
