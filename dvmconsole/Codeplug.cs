// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2024-2025 Caleb, K4PHP
*   Copyright (C) 2025 Bryan Biedenkapp, N2PLL
*   Copyright (C) 2025 Steven Jennison, KD8RHO
*   Copyright (C) 2025 Lorenzo L Romero, K2LLR
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

using fnecore.P25;
using System.IO;
using YamlDotNet.Serialization;

namespace dvmconsole
{
    /// <summary>
    /// Codeplug object used to configure the console.
    /// </summary>
    public class Codeplug
    {
        /// <summary>
        /// Enumeration of channel modes.
        /// </summary>
        public enum ChannelMode
        {
            DMR = 0,
            NXDN = 1,
            P25 = 2,
            Analog = 3
        } // public enum ChannelMode

        /*
        ** Properties
        */

        /// <summary>
        /// Loaded codeplug location used to resolve local file references.
        /// </summary>
        [YamlIgnore]
        public string SourcePath { get; internal set; }

        internal List<string> LoadWarnings { get; } = new();

        /// <summary>
        /// The location of a password-protected KFDEKC container.
        /// </summary>
        public string KeyFile { get; set; } = null;
        /// <summary>
        /// Maximum operator PTT duration in seconds. Zero disables the timeout.
        /// </summary>
        public int TransmitTimeoutSeconds
        {
            get => transmitTimeoutSeconds;
            set
            {
                if (value < 0)
                    throw new ArgumentOutOfRangeException(nameof(TransmitTimeoutSeconds), "Transmit timeout must be zero or a positive number of seconds.");
                transmitTimeoutSeconds = value;
            }
        }
        private int transmitTimeoutSeconds = 180;
        /// <summary>
        /// List of systems.
        /// </summary>
        public List<System> Systems { get; set; }
        /// <summary>
        /// List of zones (each zone becomes a tab).
        /// </summary>
        public List<Zone> Zones { get; set; }
        /// <summary>
        /// List of groups.
        /// </summary>
        public List<Group> Groups { get; set; }
        /// <summary>
        /// Backward compatibility key for legacy patch groups.
        /// </summary>
        [YamlMember(Alias = "patchGroups")]
        public List<Group> LegacyPatchGroups { get; set; }
        /// <summary>
        /// Optional flag to pass through received source ID while patch forwarding.
        /// </summary>
        public bool PatchSourceIdPassthrough { get; set; } = false;

        /*
        ** Classes
        */

        /// <summary>
        /// 
        /// </summary>
        public class System
        {
            /*
            ** Properties
            */
            
            /// <summary>
            /// Textual name for system.
            /// </summary>
            public string Name { get; set; }

            /// <summary>
            /// Textual identity string reported to the FNE core.
            /// </summary>
            public string Identity { get; set; }
            /// <summary>
            /// IP/hostname of the FNE.
            /// </summary>
            public string Address { get; set; }
            /// <summary>
            /// Port number for the FNE connection.
            /// </summary>
            public int Port { get; set; }
            /// <summary>
            /// Authentication password.
            /// </summary>
            public string Password { get; set; }

            /// <summary>
            /// Preshared Encryption key.
            /// </summary>
            public string PresharedKey { get; set; }

            /// <summary>
            /// Optional AES-256 key used to unwrap FNE key responses, separate from transport encryption.
            /// </summary>
            public string KmfPresharedKey { get; set; }
            /// <summary>
            /// Flag indicating whether or not the connection to the FNE is encrypted.
            /// </summary>
            public bool Encrypted { get; set; }

            /// <summary>
            /// Unique Peer ID.
            /// </summary>
            public uint PeerId { get; set; }

            /// <summary>
            /// Unique Radio ID.
            /// </summary>
            public string Rid { get; set; }
            /// <summary>
            /// Optional 16-bit NXDN subscriber ID for systems also using P25/DMR IDs.
            /// </summary>
            public string NxdnRid { get; set; }

            /// <summary>
            /// 
            /// </summary>
            public string AliasPath { get; set; } = "alias.yml";
            /// <summary>
            /// Automatically download RID aliases from the connected FNE.
            /// </summary>
            public bool SyncRadioAliases { get; set; } = false;
            /// <summary>
            /// Last complete FNE alias snapshot. Published snapshots are never modified.
            /// </summary>
            [YamlIgnore]
            [Newtonsoft.Json.JsonIgnore]
            public IReadOnlyDictionary<int, string> NetworkRidAliases { get; set; }
            /// <summary>
            /// 
            /// </summary>
            public List<RadioAlias> RidAlias { get; set; } = null;

            /*
            ** Methods
            */

            /// <summary>
            /// 
            /// </summary>
            /// <returns></returns>
            public override string ToString()
            {
                return Name;
            }
        } // public class System

        /// <summary>
        /// Data structure representation of the data for a zone.
        /// </summary>
        public class Zone
        {
            /*
            ** Properties
            */

            /// <summary>
            /// Textual name for zone.
            /// </summary>
            public string Name { get; set; }
            /// <summary>
            /// Tab Color in Hex (#RRGGBB)
            /// </summary>
            public string TabColor { get; set; }
            /// <summary>
            /// Tab Text Color in Hex (#RRGGBB)
            /// </summary>
            public string TabTextColor { get; set; }
            /// <summary>
            /// List of channels in the zone.
            /// </summary>
            public List<Channel> Channels { get; set; }
            /// <summary>
            /// Optional web URL stream chips displayed in this zone.
            /// </summary>
            [YamlMember(Alias = "web_streams", ApplyNamingConventions = false)]
            public List<WebStream> WebStreams { get; set; }
        } // public class Zone

        /// <summary>
        /// Data structure representation of a console group.
        /// </summary>
        public class Group
        {
            /*
            ** Properties
            */

            /// <summary>
            /// Textual name for group.
            /// </summary>
            public string Name { get; set; }
            /// <summary>
            /// Group type. Supported values: "patch", "multiselect".
            /// </summary>
            public string Type { get; set; } = "patch";

            /// <summary>
            /// Returns true for patch groups, including an omitted or blank legacy type.
            /// </summary>
            /// <returns></returns>
            public bool IsPatchGroup()
            {
                return string.IsNullOrWhiteSpace(Type) ||
                    string.Equals(Type.Trim(), "patch", StringComparison.OrdinalIgnoreCase);
            }

            /// <summary>
            /// Returns true if this group is a multiselect group.
            /// </summary>
            /// <returns></returns>
            public bool IsMultiselectGroup()
            {
                return string.Equals(Type?.Trim(), "multiselect", StringComparison.OrdinalIgnoreCase);
            }
        } // public class Group

        /// <summary>
        /// Normalizes and resolves group configuration from legacy and current keys.
        /// </summary>
        public void NormalizeGroups()
        {
            List<Group> resolved = new List<Group>();
            if (Groups != null)
                resolved.AddRange(Groups);

            if (LegacyPatchGroups != null)
            {
                foreach (Group legacy in LegacyPatchGroups)
                {
                    if (legacy == null)
                        continue;
                    if (string.IsNullOrWhiteSpace(legacy.Type))
                        legacy.Type = "patch";
                    resolved.Add(legacy);
                }
            }

            Groups = resolved
                .Where(g => g != null)
                .GroupBy(g => (g.Name ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    Group first = g.First();
                    return new Group
                    {
                        Name = first.Name?.Trim() ?? string.Empty,
                        Type = string.IsNullOrWhiteSpace(first.Type) ? "patch" : first.Type.Trim().ToLowerInvariant()
                    };
                })
                .ToList();
        }

        /// <summary>
        /// Data structure representation of the data for a channel.
        /// </summary>
        public class Channel
        {
            /*
            ** Properties
            */

            /// <summary>
            /// Textual name for channel.
            /// </summary>
            public string Name { get; set; }
            /// <summary>
            /// Textual name for system channel is a member of.
            /// </summary>
            public string System { get; set; }
            /// <summary>
            /// Talkgroup ID.
            /// </summary>
            public string Tgid { get; set; }
            /// <summary>
            /// DMR Timeslot.
            /// </summary>
            public int Slot { get; set; } = 1;
            /// <summary>
            /// Textual algorithm name.
            /// </summary>
            public string Algo { get; set; } = "none";
            /// <summary>
            /// Encryption Key ID.
            /// </summary>
            public string KeyId { get; set; }
            /// <summary>
            /// Digital Voice Mode.
            /// </summary>
            public string Mode { get; set; } = "p25";
            /// <summary>
            /// NXDN radio access number (0-63).
            /// </summary>
            public int Ran { get; set; } = 0;
            /// <summary>
            /// Optional analog voice-inversion code (0 disables scrambling).
            /// </summary>
            [YamlMember(Alias = "scrambler_code", ApplyNamingConventions = false)]
            public int ScramblerCode { get; set; } = 0;

            /// <summary>
            /// Resource color in hex (#RRGGBB or #AARRGGBB).
            /// </summary>
            public string ResourceColor { get; set; }
            /// <summary>
            /// Optional flag indicating this resource is receive-only and should not expose transmit controls.
            /// </summary>
            [YamlMember(Alias = "rx_only", ApplyNamingConventions = false)]
            public bool RxOnly { get; set; } = false;
            /// <summary>
            /// Optional flag indicating secure TX can be toggled on/off from the resource card.
            /// </summary>
            [YamlMember(Alias = "selectable_encryption", ApplyNamingConventions = false)]
            public bool SelectableEncryption { get; set; } = false;
            /// <summary>
            /// Optional fixed card size: small, normal, or large.
            /// </summary>
            [YamlMember(Alias = "card_size", ApplyNamingConventions = false)]
            public string CardSize { get; set; } = "normal";

            /*
            ** Methods
            */

            /// <summary>
            /// Helper to return the key ID as a numeric value from a string.
            /// </summary>
            /// <returns></returns>
            public ushort GetKeyId()
            {
                if (string.IsNullOrWhiteSpace(KeyId))
                    return 0;

                if (GetChannelMode() is ChannelMode.NXDN or ChannelMode.P25)
                {
                    string value = KeyId.Trim();
                    if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                        value = value.Substring(2);
                    return ushort.TryParse(value, global::System.Globalization.NumberStyles.HexNumber,
                        global::System.Globalization.CultureInfo.InvariantCulture, out ushort id) ? id : (ushort)0;
                }

                return Convert.ToUInt16(KeyId, 16);
            }

            /// <summary>
            /// Rejects invalid P25 protection settings even when selectable TX is set to clear.
            /// </summary>
            /// <param name="error">The configuration error, or null when valid.</param>
            /// <returns>True for valid P25 settings or a different channel mode.</returns>
            public bool ValidateP25EncryptionConfig(out string error)
            {
                error = null;
                if (GetChannelMode() != ChannelMode.P25)
                    return true;

                switch ((Algo ?? string.Empty).ToLowerInvariant())
                {
                    case "":
                    case "none":
                        return true;
                    case "aes":
                    case "aes256":
                    case "des":
                    case "arc4":
                        if (GetKeyId() == 0)
                            error = "P25 encryption requires a hexadecimal keyId between 1 and FFFF.";
                        break;
                    default:
                        error = "P25 supports none, aes, aes256, des, or arc4 encryption.";
                        break;
                }

                return error == null;
            }

            /// <summary>
            /// Helper to return the algorithm ID from the configured algorithm type string.
            /// </summary>
            /// <returns></returns>
            public byte GetAlgoId()
            {
                switch ((Algo ?? string.Empty).ToLowerInvariant())
                {
                    case "aes":
                    case "aes256":
                        return P25Defines.P25_ALGO_AES;
                    case "des":
                        return P25Defines.P25_ALGO_DES;
                    case "arc4":
                        return P25Defines.P25_ALGO_ARC4;
                    default:
                        return P25Defines.P25_ALGO_UNENCRYPT;
                }
            }

            /// <summary>
            /// Returns the FNE key-service algorithm, not the NXDN wire cipher number.
            /// </summary>
            public byte GetKeyRequestAlgoId() => GetChannelMode() switch
            {
                ChannelMode.NXDN => fnecore.NXDN.NXDNCrypto.ToKeyRequestAlgorithm(GetNxdnCipherType()),
                ChannelMode.DMR => 0,
                _ => GetAlgoId()
            };

            /// <summary>
            /// Returns true when TX encryption is configured; this does not check loaded key material.
            /// </summary>
            /// <returns></returns>
            public bool HasEncryptionConfig()
            {
                if (GetChannelMode() == ChannelMode.Analog)
                    return false;
                if (GetChannelMode() == ChannelMode.NXDN)
                    return GetNxdnCipherType() != 0;
                if (GetChannelMode() == ChannelMode.DMR)
                    return GetDmrAlgorithmId() != 0;
                return GetAlgoId() != P25Defines.P25_ALGO_UNENCRYPT && GetKeyId() > 0;
            }

            /// <summary>
            /// Analog inversion uses a codeplug frequency, not an FNE encryption key.
            /// </summary>
            public bool HasSelectableTxProtection() => GetChannelMode() == ChannelMode.Analog
                ? AnalogVoiceInversion.TryGetFrequency(ScramblerCode, out _)
                : HasEncryptionConfig();

            /// <summary>
            /// Returns the NXDN wire cipher, distinct from P25 KMM algorithm IDs.
            /// Unknown algorithms remain invalid rather than falling back to clear TX.
            /// </summary>
            public byte GetNxdnCipherType() => (Algo ?? string.Empty).ToLowerInvariant() switch
            {
                "" or "none" => 0,
                "ehr" or "scrambler" => 1,
                "des" => 2,
                "aes" or "aes256" => 3,
                _ => byte.MaxValue
            };

            /// <summary>Returns the DMR Association wire algorithm ID.</summary>
            public byte GetDmrAlgorithmId() => (Algo ?? string.Empty).ToLowerInvariant() switch
            {
                "" or "none" => 0,
                "arc4" => 1,
                "des" or "des-ofb" => 2,
                "aes" or "aes256" or "aes-256" => 5,
                _ => byte.MaxValue
            };

            public string GetSourceRid(System system) =>
                GetChannelMode() == ChannelMode.NXDN && !string.IsNullOrWhiteSpace(system?.NxdnRid)
                    ? system.NxdnRid : system?.Rid;

            /// <summary>
            /// Helper to return the channel mode.
            /// </summary>
            /// <returns></returns>
            public ChannelMode GetChannelMode()
            {
                if (Enum.TryParse(typeof(ChannelMode), Mode, ignoreCase: true, out var result))
                    return (ChannelMode)result;

                return ChannelMode.P25;
            }
        } // public class Channel

        /// <summary>
        /// Data structure representation of a web audio stream chip.
        /// </summary>
        public class WebStream
        {
            /// <summary>
            /// Display name for the stream chip.
            /// </summary>
            public string Name { get; set; }
            /// <summary>
            /// HTTP/HTTPS audio stream URL.
            /// </summary>
            public string Url { get; set; }
            /// <summary>
            /// Optional HTTP Basic Auth username for protected streams.
            /// </summary>
            public string AuthUsername { get; set; }
            /// <summary>
            /// Optional HTTP Basic Auth password for protected streams.
            /// </summary>
            public string AuthPassword { get; set; }
            /// <summary>
            /// Optional idle color in hex (#RRGGBB or #AARRGGBB).
            /// </summary>
            public string IdleColor { get; set; }
        } // public class WebStream

        /// <summary>
        /// Helper to return a system by looking up a <see cref="Channel"/>
        /// </summary>
        /// <param name="channel"></param>
        /// <returns></returns>
        public System GetSystemForChannel(Channel channel)
        {
            if (channel == null || string.IsNullOrWhiteSpace(channel.System))
                return null;

            return Systems?.FirstOrDefault(s => ResourceIdentity.SystemMatches(s.Name, channel.System));
        }

        /// <summary>
        /// Resolve local files beside the codeplug, not the process working directory.
        /// </summary>
        public string ResolveFilePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            return Path.GetFullPath(path, Path.GetDirectoryName(SourcePath));
        }

    } //public class Codeplug
} // namespace dvmconsole
