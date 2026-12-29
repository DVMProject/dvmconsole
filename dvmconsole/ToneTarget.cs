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
        /// Builds a target from saved values. An invalid mode or timeslot is kept, so it matches no channel until the
        /// user chooses again.
        /// </summary>
        public static ToneTarget Create(string resourceKey, Codeplug.ChannelMode? mode, int timeslot)
        {
            string key = (resourceKey ?? string.Empty).Trim().ToLowerInvariant();
            return new ToneTarget(key, mode, mode is null or Codeplug.ChannelMode.DMR ? timeslot : 0);
        }

        /// <summary>True when saved by a build that only stored the key.</summary>
        [JsonIgnore]
        public bool IsKeyOnly => Mode == null && Timeslot == 0;

        /// <summary>
        /// Returns a target for the same talkgroup that matches no channel until the user chooses again, even if the
        /// codeplug later leaves only one.
        /// </summary>
        public ToneTarget NeedsReselect() => this with { Mode = null, Timeslot = -1 };

        /// <summary>True when the mode, and the timeslot for DMR, are valid.</summary>
        [JsonIgnore]
        public bool IsComplete => Mode != null && Enum.IsDefined(Mode.Value) &&
            (Mode != Codeplug.ChannelMode.DMR || Timeslot is 1 or 2);

        /// <summary>
        /// Checks whether this saved target can mean the given channel. If only the key was saved, only that is compared.
        /// </summary>
        public bool Covers(ToneTarget channel)
        {
            return ResourceKey.Length > 0 && ResourceKey == channel.ResourceKey && (IsKeyOnly || this == channel);
        }
    }

    /// <summary>
    /// Saved target fields shared by timed announcements and tone presets.
    /// </summary>
    public abstract class ToneTargetConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>System/talkgroup key. Its format is unchanged so older builds can still read it.</summary>
        public string TargetResourceKey { get; set; } = string.Empty;
        public Codeplug.ChannelMode? TargetMode { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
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
