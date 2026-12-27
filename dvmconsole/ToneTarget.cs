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

using Newtonsoft.Json;

namespace dvmconsole
{
    /// <summary>
    /// Identifies the channel a timed announcement or tone preset is sent to.
    /// </summary>
    /// <param name="ResourceKey">Shared system/talkgroup key from <see cref="ResourceIdentity"/>.</param>
    /// <param name="Mode">Channel mode, or null when saved by a build that only stored the key.</param>
    /// <param name="Timeslot">DMR timeslot (1 or 2), or 0 for other modes.</param>
    public sealed record ToneTarget(string ResourceKey, Codeplug.ChannelMode? Mode, int Timeslot)
    {
        /// <summary>No saved channel.</summary>
        public static readonly ToneTarget None = new(string.Empty, null, 0);

        /// <summary>
        /// Builds the target for a configured channel.
        /// </summary>
        public static ToneTarget For(Codeplug.Channel channel)
        {
            return channel == null ? None :
                Create(ResourceIdentity.Build(channel.System, channel.Tgid), channel.GetChannelMode(), Math.Max(1, channel.Slot));
        }

        /// <summary>
        /// Builds a target from saved values. An invalid mode or timeslot is dropped rather than guessed.
        /// </summary>
        public static ToneTarget Create(string resourceKey, Codeplug.ChannelMode? mode, int timeslot)
        {
            string key = (resourceKey ?? string.Empty).Trim().ToLowerInvariant();
            bool dmr = mode == Codeplug.ChannelMode.DMR;
            if (key.Length == 0 || mode == null || !Enum.IsDefined(mode.Value) || (dmr && timeslot is not (1 or 2)))
                return new ToneTarget(key, null, 0);

            return new ToneTarget(key, mode, dmr ? timeslot : 0);
        }

        /// <summary>
        /// Checks whether this saved target can mean the given channel. Without a mode, only the key is compared.
        /// </summary>
        public bool Covers(ToneTarget channel)
        {
            return ResourceKey.Length > 0 && ResourceKey == channel.ResourceKey &&
                (Mode == null || (Mode == channel.Mode && Timeslot == channel.Timeslot));
        }
    }

    /// <summary>
    /// Saved target fields shared by timed announcements and tone presets.
    /// </summary>
    public abstract class ToneTargetConfig
    {
        /// <summary>System/talkgroup key. Its format is unchanged so older builds can still read it.</summary>
        public string TargetResourceKey { get; set; } = string.Empty;
        public Codeplug.ChannelMode? TargetMode { get; set; }
        public int TargetTimeslot { get; set; }

        [JsonIgnore]
        public ToneTarget Target
        {
            get => ToneTarget.Create(TargetResourceKey, TargetMode, TargetTimeslot);
            set
            {
                TargetResourceKey = value?.ResourceKey ?? string.Empty;
                TargetMode = value?.Mode;
                TargetTimeslot = value?.Timeslot ?? 0;
            }
        }
    }
}
