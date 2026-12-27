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
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace dvmconsole
{
    /// <summary>
    /// Reads a detached codeplug before any resources, connections or profile settings change.
    /// </summary>
    internal static class CodeplugLoader
    {
        internal static Codeplug Load(string filePath)
        {
            Codeplug candidate;
            try
            {
                filePath = Path.GetFullPath(filePath);
                string yaml = File.ReadAllText(filePath);
                candidate = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .IgnoreUnmatchedProperties()
                    .WithDuplicateKeyChecking()
                    .Build()
                    .Deserialize<Codeplug>(yaml);
            }
            catch (YamlException ex)
            {
                // Parser messages can contain the value of a password or key.
                string reason = ex.GetBaseException() is ArgumentOutOfRangeException { ParamName: nameof(Codeplug.TransmitTimeoutSeconds) }
                    ? "transmitTimeoutSeconds must be zero or greater."
                    : "Check indentation, duplicate keys and value types.";
                throw new InvalidDataException($"Invalid YAML at line {ex.Start.Line}, column {ex.Start.Column}. {reason}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                throw new InvalidDataException($"Cannot read the codeplug. {ex.Message}");
            }

            if (candidate?.Zones == null || candidate.Zones.Count == 0)
                throw new InvalidDataException("Missing or empty 'zones'. Add at least one zone.");

            candidate.SourcePath = filePath;
            candidate.NormalizeGroups();
            List<string> errors = new();
            Dictionary<string, string> systemNames = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> shortNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (Codeplug.System system in candidate.Systems ?? new())
            {
                if (string.IsNullOrWhiteSpace(system?.Name))
                {
                    errors.Add("A system is missing 'name'.");
                    continue;
                }

                string name = system.Name.Trim();
                system.Name = name.Length > MainWindow.MAX_SYSTEM_NAME_LEN ? name[..MainWindow.MAX_SYSTEM_NAME_LEN] : name;
                if (!shortNames.Add(system.Name))
                    errors.Add($"System '{name}': 'name' must be unique within the first {MainWindow.MAX_SYSTEM_NAME_LEN} characters.");
                systemNames[name] = system.Name;
                systemNames[system.Name] = system.Name;
                if (string.IsNullOrWhiteSpace(system.Address))
                    errors.Add($"System '{name}': missing 'address'.");
                if (system.Port is < 1 or > 65535)
                    errors.Add($"System '{name}': 'port' must be between 1 and 65535.");
                if (!string.IsNullOrWhiteSpace(system.KmfPresharedKey) &&
                    (system.KmfPresharedKey.Length != 64 || !system.KmfPresharedKey.All(Uri.IsHexDigit)))
                    errors.Add($"System '{name}': 'kmfPresharedKey' must contain 64 hexadecimal characters.");
            }

            foreach (Codeplug.Zone zone in candidate.Zones)
            {
                if (string.IsNullOrWhiteSpace(zone?.Name))
                {
                    errors.Add("A zone is missing 'name'.");
                    continue;
                }

                foreach (Codeplug.Channel channel in zone.Channels ?? new())
                {
                    if (string.IsNullOrWhiteSpace(channel?.Name))
                    {
                        errors.Add($"Zone '{zone.Name}': a channel is missing 'name'.");
                        continue;
                    }

                    string location = $"Zone '{zone.Name}', channel '{channel.Name}'";
                    if (!systemNames.TryGetValue(channel.System?.Trim() ?? string.Empty, out string systemName))
                        errors.Add($"{location}: unknown or missing 'system' ({channel.System}).");
                    else
                        channel.System = systemName;

                    if (!uint.TryParse(channel.Tgid, out uint tgid) || tgid == 0)
                        errors.Add($"{location}: 'tgid' must be a positive integer.");

                    channel.Mode = channel.Mode?.Trim();
                    if (!Enum.GetNames<Codeplug.ChannelMode>().Contains(channel.Mode, StringComparer.OrdinalIgnoreCase))
                        errors.Add($"{location}: invalid 'mode' ({channel.Mode}). Use p25, dmr, nxdn or analog.");
                    else if (channel.GetChannelMode() == Codeplug.ChannelMode.DMR && channel.Slot is not (1 or 2))
                        errors.Add($"{location}: invalid DMR 'slot' ({channel.Slot}). Use 1 or 2.");
                    else if (!channel.ValidateP25EncryptionConfig(out string encryptionError))
                        candidate.LoadWarnings.Add($"{location}: {encryptionError} TX is blocked until corrected.");

                    if (channel.Name.Length > MainWindow.MAX_CHANNEL_NAME_LEN)
                        channel.Name = channel.Name[..MainWindow.MAX_CHANNEL_NAME_LEN];
                }

                foreach (Codeplug.WebStream stream in zone.WebStreams ?? new())
                {
                    if (string.IsNullOrWhiteSpace(stream?.Name))
                        errors.Add($"Zone '{zone.Name}': a web stream is missing 'name'.");
                    else if (string.IsNullOrWhiteSpace(stream.Url))
                        errors.Add($"Zone '{zone.Name}', web stream '{stream.Name}': missing 'url'.");
                }
            }

            foreach (Codeplug.Group group in candidate.Groups)
            {
                if (string.IsNullOrWhiteSpace(group.Name))
                    errors.Add("A group is missing 'name'.");
                if (!group.IsPatchGroup() && !group.IsMultiselectGroup())
                    errors.Add($"Group '{group.Name}': invalid 'type'. Use patch or multiselect.");
            }

            if (errors.Count > 0)
            {
                string message = string.Join(Environment.NewLine, errors.Take(10));
                if (errors.Count > 10)
                    message += $"{Environment.NewLine}And {errors.Count - 10} more errors.";
                throw new InvalidDataException(message);
            }
            return candidate;
        }
    }
}
