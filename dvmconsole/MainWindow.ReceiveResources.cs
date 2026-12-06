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

using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private readonly Dictionary<string, ChannelBox> receiveOutputOwners = new();

        /// <summary>Matches copies of one receive resource, not unrelated modes or DMR slots.</summary>
        private static bool MatchesReceiveResource(ChannelBox left, ChannelBox right)
        {
            Codeplug.Channel a = left?.ConfiguredChannel;
            Codeplug.Channel b = right?.ConfiguredChannel;
            return a != null && b != null && ResourceIdentity.SystemMatches(a.System, b.System) &&
                a.Tgid == b.Tgid && a.GetChannelMode() == b.GetChannelMode() &&
                (a.GetChannelMode() != Codeplug.ChannelMode.DMR || a.Slot == b.Slot);
        }

        /// <summary>
        /// Cards decode independently, but their shared audio, recording and patch sinks
        /// must receive each frame once. Use the same stable order as the RX handlers.
        /// </summary>
        private bool OwnsReceiveOutput(ChannelBox channel)
        {
            if (channel?.ConfiguredChannel == null)
                return true;
            Codeplug.Channel config = channel.ConfiguredChannel;
            string key = ResourceIdentity.Build(config.System, config.Tgid) + $"|{config.GetChannelMode()}" +
                (config.GetChannelMode() == Codeplug.ChannelMode.DMR ? $"|slot:{config.Slot}" : string.Empty);
            if (receiveOutputOwners.TryGetValue(key, out ChannelBox current) && current.IsSelected &&
                current.IsEnabled && !current.IsOperatorTransmitting && current.TxStreamId == 0)
                return ReferenceEquals(current, channel);
            ChannelBox[] listeners = selectedChannelsManager.GetSelectedChannels()
                .Where(other => other.IsEnabled && !other.IsOperatorTransmitting && other.TxStreamId == 0 &&
                    MatchesReceiveResource(other, channel)).ToArray();
            // Keep a decoder already in the call when the previous copy is deselected.
            // Reselecting another card must not steal audio while it acquires late-entry crypto.
            ChannelBox owner = listeners.OrderByDescending(other => other.IsReceiving).ThenBy(other => other.InternalID).FirstOrDefault();
            if (owner == null)
                receiveOutputOwners.Remove(key);
            else
                receiveOutputOwners[key] = owner;
            // With no remaining listener, the departing card must still close the sinks.
            return owner == null || ReferenceEquals(owner, channel);
        }

        /// <summary>Process the shared sink owner before copies so call boundaries finalize once.</summary>
        private IEnumerable<ChannelBox> GetReceiveChannels()
        {
            return selectedChannelsManager.GetSelectedChannels().OrderBy(channel => channel.InternalID)
                .OrderBy(channel => OwnsReceiveOutput(channel) ? 0 : 1).ToArray();
        }

        /// <summary>Runtime-only status key; duplicate cards must not reset each other's call state.</summary>
        private static string BuildReceiveStatusKey(ChannelBox channel)
        {
            Codeplug.Channel config = channel.ConfiguredChannel;
            return ResourceIdentity.Build(config.System, config.Tgid) + $"|rx-card:{channel.InternalID}";
        }

        private void OutputReceivedAudio(ChannelBox channel, string systemName, uint streamId, uint sourceId, byte[] pcm)
        {
            if (!OwnsReceiveOutput(channel))
                return;
            if (!ShouldMuteRxPlayback())
                audioManager.AddTalkgroupStream(channel.AudioOutputKey, pcm);
            AppendTarRxAudio(systemName, channel.DstId, streamId, pcm);
            patchManager.HandleAudio(systemName, channel.DstId, streamId, sourceId, pcm);
        }

        /// <summary>One event-history row per call, with a local history row on every copy.</summary>
        private ReceivedCallHistory CreateReceiveHistory(ChannelBox channel, uint streamId, uint sourceId,
            string alias, DateTime time, Task<TarRecordingMetadata> recording)
        {
            CallEntry global = selectedChannelsManager.GetSelectedChannels()
                .Where(other => !ReferenceEquals(other, channel) && MatchesReceiveResource(other, channel) &&
                    other.RxCall.Active && other.RxCall.StreamId == streamId &&
                    other.RxCall.PeerId == channel.RxCall.PeerId && other.RxCall.SourceId == sourceId)
                .Select(other => other.RxHistory?.GlobalEntry).FirstOrDefault(entry => entry != null);
            string name = channel.ConfiguredChannel.Name;
            int destination = int.Parse(channel.DstId);
            string timestamp = time.ToString("HH:mm:ss");
            global ??= callHistoryWindow.AddCall(name, (int)sourceId, destination, alias, timestamp, recording);
            global.Recording ??= recording;
            return new ReceivedCallHistory(streamId, global,
                channel.AddCall(name, (int)sourceId, destination, alias, timestamp, recording));
        }
    }
}
