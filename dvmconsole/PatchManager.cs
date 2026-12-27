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
*   Copyright (C) 2026 Lorenzo L. Romero, K2LLR
*
*/

namespace dvmconsole
{
    /// <summary>
    /// Runtime manager for patch group forwarding state.
    /// </summary>
    public class PatchManager
    {
        private sealed class PatchMember
        {
            public string SystemName { get; set; } = string.Empty;
            public string Tgid { get; set; } = string.Empty;
            public string Key => BuildKey(SystemName, Tgid);
        }

        private sealed class ActiveSource
        {
            public string SourceKey { get; set; } = string.Empty;
            public uint StreamId { get; set; }
            public uint SourceId { get; set; }
            public bool SourceIdLatched { get; set; }
            public DateTime LastActivityUtc { get; set; }
        }

        private sealed class ForwardTarget
        {
            public string SystemName { get; set; } = string.Empty;
            public string Tgid { get; set; } = string.Empty;
            public string MemberKey { get; set; } = string.Empty;
            public uint StreamId { get; set; }
            public uint OutboundSourceId { get; set; }
        }

        private sealed class GroupRuntime
        {
            public string GroupName { get; set; } = string.Empty;
            public List<PatchMember> Members { get; set; } = new List<PatchMember>();
            public bool OneWay { get; set; }
            public ActiveSource Source { get; set; }
            public Dictionary<string, ForwardTarget> ActiveTargets { get; set; } = new Dictionary<string, ForwardTarget>();
        }

        private sealed class GroupMembership
        {
            public List<PatchMember> Members { get; set; } = new List<PatchMember>();
            public bool OneWay { get; set; }
        }

        private readonly struct StartWorkItem
        {
            public StartWorkItem(string groupName, int generation, ActiveSource source, PatchMember member, uint sourceId, bool passthrough)
            {
                GroupName = groupName;
                Generation = generation;
                Source = source;
                Member = member;
                SourceId = sourceId;
                Passthrough = passthrough;
            }

            public string GroupName { get; }
            public int Generation { get; }
            public ActiveSource Source { get; }
            public PatchMember Member { get; }
            public uint SourceId { get; }
            public bool Passthrough { get; }
        }

        private readonly struct StopWorkItem
        {
            public StopWorkItem(string systemName, string tgid, uint streamId, uint sourceId)
            {
                SystemName = systemName;
                Tgid = tgid;
                StreamId = streamId;
                SourceId = sourceId;
            }

            public string SystemName { get; }
            public string Tgid { get; }
            public uint StreamId { get; }
            public uint SourceId { get; }
        }

        private readonly struct AudioWorkItem
        {
            public AudioWorkItem(string systemName, string tgid, uint sourceId, uint streamId)
            {
                SystemName = systemName;
                Tgid = tgid;
                SourceId = sourceId;
                StreamId = streamId;
            }

            public string SystemName { get; }
            public string Tgid { get; }
            public uint SourceId { get; }
            public uint StreamId { get; }
        }

        private readonly Func<string, string, uint, string, uint, uint> beginForward;
        private readonly Action<string, string, uint, uint> endForward;
        private readonly Action<string, string, byte[], uint, uint> sendForwardAudio;
        private readonly Func<string, string, uint> getFallbackSourceId;

        private readonly object sync = new object();
        private readonly Dictionary<string, GroupRuntime> groups = new Dictionary<string, GroupRuntime>();
        private readonly HashSet<string> outboundStreams = new HashSet<string>();
        private readonly Dictionary<string, DateTime> recentlyEndedOutboundStreams = new Dictionary<string, DateTime>();
        private readonly HashSet<string> activeTargetKeys = new HashSet<string>();
        // A destination stays reserved while a start or stop callback is in flight.
        private readonly HashSet<string> reservedTargetKeys = new HashSet<string>();

        private bool sourceIdPassthrough = false;
        private int membershipGeneration = 0;
        private static readonly TimeSpan LatePacketSuppressWindow = TimeSpan.FromMilliseconds(2000);

        /// <summary>
        /// Initializes a new instance of the <see cref="PatchManager"/> class.
        /// </summary>
        /// <param name="beginForward">Receives system, talkgroup, outbound source ID, inbound source key and inbound
        /// stream ID. Acquires a fresh outbound stream, or returns zero on failure; failures are retried on every
        /// inbound audio frame, and the inbound key and stream identify the call being retried.
        /// The callback must roll back any partial acquisition before throwing.</param>
        /// <param name="endForward">Releases only the matching outbound stream, including local cleanup
        /// when sending the terminator fails.</param>
        /// <param name="sendForwardAudio">Receives system, talkgroup, PCM, source ID and expected outbound stream ID.
        /// The callback must reject audio if the destination no longer owns that stream.</param>
        /// <param name="getFallbackSourceId"></param>
        public PatchManager(
            Func<string, string, uint, string, uint, uint> beginForward,
            Action<string, string, uint, uint> endForward,
            Action<string, string, byte[], uint, uint> sendForwardAudio,
            Func<string, string, uint> getFallbackSourceId)
        {
            this.beginForward = beginForward;
            this.endForward = endForward;
            this.sendForwardAudio = sendForwardAudio;
            this.getFallbackSourceId = getFallbackSourceId;
        }

        /// <summary>
        /// Sets source ID passthrough behavior.
        /// </summary>
        /// <param name="enabled"></param>
        public void SetSourceIdPassthrough(bool enabled)
        {
            lock (sync)
                sourceIdPassthrough = enabled;
        }

        /// <summary>
        /// Applies committed patch memberships transactionally.
        /// </summary>
        /// <param name="memberships"></param>
        public void ApplyMemberships(Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            ApplyMemberships(memberships, null);
        }

        /// <summary>
        /// Applies committed patch memberships transactionally, including per-group one-way mode.
        /// </summary>
        /// <param name="memberships"></param>
        /// <param name="oneWayModes"></param>
        public void ApplyMemberships(
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships,
            Dictionary<string, bool> oneWayModes)
        {
            Dictionary<string, GroupMembership> incoming = NormalizeMemberships(memberships, oneWayModes);
            List<StopWorkItem> stops = new List<StopWorkItem>();

            lock (sync)
            {
                if (MembershipsEqual(incoming))
                    return;

                membershipGeneration++;

                List<string> keysToRemove = groups.Keys
                    .Where(k => !incoming.ContainsKey(k) ||
                        !MembersEqual(groups[k].Members, incoming[k].Members, groups[k].OneWay) ||
                        groups[k].OneWay != incoming[k].OneWay)
                    .ToList();

                foreach (string key in keysToRemove)
                {
                    GroupRuntime group = groups[key];
                    CollectAndClearStops(group, stops);
                    groups.Remove(key);
                }

                foreach (KeyValuePair<string, GroupMembership> kvp in incoming)
                {
                    if (groups.ContainsKey(kvp.Key))
                        continue;

                    groups[kvp.Key] = new GroupRuntime
                    {
                        GroupName = kvp.Key,
                        Members = kvp.Value.Members,
                        OneWay = kvp.Value.OneWay
                    };
                }

            }

            ExecuteStops(stops);
        }

        /// <summary>
        /// Handles call start from an inbound member.
        /// </summary>
        public void HandleCallStart(string systemName, string tgid, uint streamId, uint sourceId)
        {
            string sourceKey = BuildKey(systemName, tgid);
            if (IsPatchedTransmitStream(systemName, tgid, streamId))
                return;

            List<StartWorkItem> starts = new List<StartWorkItem>();
            List<StopWorkItem> stops = new List<StopWorkItem>();
            lock (sync)
            {
                bool passthrough = sourceIdPassthrough;
                int generation = membershipGeneration;
                DateTime now = DateTime.UtcNow;

                foreach (GroupRuntime group in groups.Values.Where(g => IsEligibleSource(g, sourceKey)))
                {
                    if (group.Source != null)
                    {
                        bool sameSourceStream = group.Source.SourceKey == sourceKey && group.Source.StreamId == streamId;
                        if (sameSourceStream)
                            continue;

                        // If call-end was missed and the previous source has gone quiet,
                        // recover automatically by failing over to the new inbound source.
                        if (!IsSourceStale(group.Source, now))
                            continue;

                        CollectAndClearStops(group, stops);
                        group.Source = null;
                    }

                    group.Source = new ActiveSource
                    {
                        SourceKey = sourceKey,
                        StreamId = streamId,
                        SourceId = sourceId,
                        SourceIdLatched = sourceId != 0,
                        LastActivityUtc = now
                    };

                    foreach (PatchMember member in group.Members.Where(m => m.Key != sourceKey))
                        starts.Add(new StartWorkItem(group.GroupName, generation, group.Source, member, sourceId, passthrough));
                }
            }

            ExecuteStops(stops);
            ExecuteStarts(starts);
        }

        /// <summary>
        /// Handles inbound audio from a potential patch source.
        /// </summary>
        public void HandleAudio(string systemName, string tgid, uint streamId, uint sourceId, byte[] pcm)
        {
            string sourceKey = BuildKey(systemName, tgid);
            if (IsPatchedTransmitStream(systemName, tgid, streamId))
                return;

            List<StartWorkItem> starts = new List<StartWorkItem>();
            List<StopWorkItem> stops = new List<StopWorkItem>();
            List<AudioWorkItem> sends = new List<AudioWorkItem>();
            List<(GroupRuntime Group, ActiveSource Source)> audioSources = new List<(GroupRuntime, ActiveSource)>();
            lock (sync)
            {
                bool passthrough = sourceIdPassthrough;
                int generation = membershipGeneration;
                DateTime now = DateTime.UtcNow;

                foreach (GroupRuntime group in groups.Values.Where(g => IsEligibleSource(g, sourceKey)))
                {
                    bool sourceStarted = false;
                    if (group.Source == null || (group.Source.SourceKey != sourceKey || group.Source.StreamId != streamId) && IsSourceStale(group.Source, now))
                    {
                        if (group.Source != null)
                            CollectAndClearStops(group, stops);

                        group.Source = new ActiveSource
                        {
                            SourceKey = sourceKey,
                            StreamId = streamId,
                            SourceId = sourceId,
                            SourceIdLatched = sourceId != 0,
                            LastActivityUtc = now
                        };
                        sourceStarted = true;
                    }

                    if (group.Source.SourceKey != sourceKey || group.Source.StreamId != streamId)
                        continue;

                    group.Source.LastActivityUtc = now;

                    // Passthrough source ID is latched once per active source stream.
                    // If call start provided 0, latch the first non-zero ID observed.
                    if (passthrough && !group.Source.SourceIdLatched && sourceId != 0)
                    {
                        group.Source.SourceId = sourceId;
                        group.Source.SourceIdLatched = true;
                        foreach (ForwardTarget target in group.ActiveTargets.Values)
                            target.OutboundSourceId = sourceId;
                    }

                    // Retry missing targets on source progress. ExecuteStarts uses the
                    // configured fallback RID when passthrough has no source ID yet.
                    if (sourceStarted || !passthrough || group.Source.SourceIdLatched)
                    {
                        foreach (PatchMember member in group.Members.Where(m => m.Key != sourceKey && !group.ActiveTargets.ContainsKey(m.Key)))
                            starts.Add(new StartWorkItem(group.GroupName, generation, group.Source, member, group.Source.SourceId, passthrough));
                    }

                    audioSources.Add((group, group.Source));
                }
            }

            ExecuteStops(stops);
            ExecuteStarts(starts);

            // Include newly accepted targets, but never attach this frame to a replacement source.
            lock (sync)
            {
                foreach (var audioSource in audioSources)
                {
                    if (groups.TryGetValue(audioSource.Group.GroupName, out GroupRuntime group) &&
                        ReferenceEquals(group, audioSource.Group) && ReferenceEquals(group.Source, audioSource.Source))
                    {
                        sends.AddRange(group.ActiveTargets.Values.Select(t =>
                            new AudioWorkItem(t.SystemName, t.Tgid, t.OutboundSourceId, t.StreamId)));
                    }
                }
            }

            foreach (AudioWorkItem send in sends)
            {
                lock (sync)
                {
                    if (!outboundStreams.Contains(BuildStreamKey(send.SystemName, send.Tgid, send.StreamId)))
                        continue;
                }
                sendForwardAudio(send.SystemName, send.Tgid, pcm, send.SourceId, send.StreamId);
            }
        }

        /// <summary>
        /// Handles call end from an inbound member.
        /// </summary>
        public void HandleCallEnd(string systemName, string tgid, uint streamId)
        {
            string sourceKey = BuildKey(systemName, tgid);
            List<StopWorkItem> stops = new List<StopWorkItem>();

            lock (sync)
            {
                foreach (GroupRuntime group in groups.Values)
                {
                    if (group.Source == null)
                        continue;
                    if (group.Source.SourceKey != sourceKey || group.Source.StreamId != streamId)
                        continue;

                    CollectAndClearStops(group, stops);
                    group.Source = null;
                }
            }

            ExecuteStops(stops);
        }

        /// <summary>
        /// Stops active calls involving a deselected resource without changing group membership.
        /// </summary>
        public void StopMember(string systemName, string tgid)
        {
            string memberKey = BuildKey(systemName, tgid);
            List<StopWorkItem> stops = new List<StopWorkItem>();
            lock (sync)
            {
                // Reject starts already in flight; eligible destinations can retry on the next audio frame.
                membershipGeneration++;
                foreach (GroupRuntime group in groups.Values)
                {
                    if (group.Source?.SourceKey == memberKey)
                    {
                        CollectAndClearStops(group, stops);
                        group.Source = null;
                    }
                    else if (group.ActiveTargets.Remove(memberKey, out ForwardTarget target))
                    {
                        stops.Add(new StopWorkItem(target.SystemName, target.Tgid, target.StreamId, target.OutboundSourceId));
                        string streamKey = BuildStreamKey(target.SystemName, target.Tgid, target.StreamId);
                        outboundStreams.Remove(streamKey);
                        recentlyEndedOutboundStreams[streamKey] = DateTime.UtcNow + LatePacketSuppressWindow;
                        activeTargetKeys.Remove(memberKey);
                        reservedTargetKeys.Add(memberKey);
                    }
                }
            }
            ExecuteStops(stops);
        }

        /// <summary>
        /// Determines if a stream belongs to patch-generated traffic.
        /// </summary>
        public bool IsPatchedTransmitStream(string systemName, string tgid, uint streamId)
        {
            lock (sync)
            {
                CleanupExpiredRecentlyEndedUnsafe();
                string streamKey = BuildStreamKey(systemName, tgid, streamId);
                return outboundStreams.Contains(streamKey) || recentlyEndedOutboundStreams.ContainsKey(streamKey);
            }
        }

        /// <summary>
        /// Determines if a member is currently forwarding as a patch destination.
        /// </summary>
        public bool IsForwardTargetActive(string systemName, string tgid)
        {
            lock (sync)
                return activeTargetKeys.Contains(BuildKey(systemName, tgid));
        }

        /// <summary>
        /// Cleans up patch sources that appear stale because no call end was observed.
        /// </summary>
        public int CleanupStaleSources()
        {
            List<StopWorkItem> stops = new List<StopWorkItem>();
            int cleanedSources = 0;

            lock (sync)
            {
                DateTime now = DateTime.UtcNow;
                foreach (GroupRuntime group in groups.Values.Where(g => g.Source != null && IsSourceStale(g.Source, now)).ToList())
                {
                    if (group.Source != null)
                    {
                        Log.WriteWarning($"Patch group '{group.GroupName}' source stream {group.Source.StreamId} timed out without a call end. Cleaning up patch target state.");
                        CollectAndClearStops(group, stops);
                        group.Source = null;
                        cleanedSources++;
                    }
                }
            }

            ExecuteStops(stops);
            return cleanedSources;
        }

        /// <summary>
        /// Executes deferred start operations and reconciles state safely.
        /// </summary>
        /// <param name="starts"></param>
        private void ExecuteStarts(List<StartWorkItem> starts)
        {
            foreach (StartWorkItem start in starts)
            {
                lock (sync)
                {
                    if (!IsStartCurrentUnsafe(start) || activeTargetKeys.Contains(start.Member.Key) ||
                        !reservedTargetKeys.Add(start.Member.Key))
                        continue;
                }

                bool ownsReservation = true;
                try
                {
                    uint outboundSourceId = start.Passthrough && start.SourceId != 0
                        ? start.SourceId : getFallbackSourceId(start.Member.SystemName, start.Member.Tgid);

                    // Fallback resolution may dispatch to the UI and invalidate the queued source.
                    lock (sync)
                    {
                        if (!IsStartCurrentUnsafe(start))
                            continue;
                    }

                    uint streamId = beginForward(start.Member.SystemName, start.Member.Tgid, outboundSourceId,
                        start.Source.SourceKey, start.Source.StreamId);
                    if (streamId == 0)
                        continue;

                    bool accepted = false;
                    lock (sync)
                    {
                        if (IsStartCurrentUnsafe(start))
                        {
                            groups[start.GroupName].ActiveTargets[start.Member.Key] = new ForwardTarget
                            {
                                SystemName = start.Member.SystemName,
                                Tgid = start.Member.Tgid,
                                MemberKey = start.Member.Key,
                                StreamId = streamId,
                                OutboundSourceId = outboundSourceId
                            };

                            string streamKey = BuildStreamKey(start.Member.SystemName, start.Member.Tgid, streamId);
                            outboundStreams.Add(streamKey);
                            recentlyEndedOutboundStreams.Remove(streamKey);
                            activeTargetKeys.Add(start.Member.Key);
                            // Transfer the reservation to active ownership atomically. A concurrent
                            // stop can now reserve the destination until its callback completes.
                            reservedTargetKeys.Remove(start.Member.Key);
                            ownsReservation = false;
                            accepted = true;
                        }
                        else
                        {
                            recentlyEndedOutboundStreams[BuildStreamKey(start.Member.SystemName, start.Member.Tgid, streamId)] =
                                DateTime.UtcNow + LatePacketSuppressWindow;
                        }
                    }

                    if (accepted)
                        continue;

                    // Keep the destination reserved until compensation finishes; otherwise a
                    // replacement could acquire the same resource while this end is still pending.
                    endForward(start.Member.SystemName, start.Member.Tgid, streamId, outboundSourceId);
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"Patch forward start failed for {start.Member.SystemName} TG {start.Member.Tgid}: {ex.Message}");
                }
                finally
                {
                    if (ownsReservation)
                    {
                        lock (sync)
                            reservedTargetKeys.Remove(start.Member.Key);
                    }
                }
            }
        }

        /// <summary>
        /// Validates queued work against the exact source lifetime while holding the manager lock.
        /// </summary>
        private bool IsStartCurrentUnsafe(StartWorkItem start)
        {
            return membershipGeneration == start.Generation &&
                groups.TryGetValue(start.GroupName, out GroupRuntime group) &&
                ReferenceEquals(group.Source, start.Source) &&
                group.Members.Any(m => m.Key == start.Member.Key);
        }

        /// <summary>
        /// Executes deferred stop operations.
        /// </summary>
        /// <param name="stops"></param>
        private void ExecuteStops(List<StopWorkItem> stops)
        {
            foreach (StopWorkItem stop in stops)
            {
                try
                {
                    endForward(stop.SystemName, stop.Tgid, stop.StreamId, stop.SourceId);
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"Patch forward stop failed for {stop.SystemName} TG {stop.Tgid}, stream {stop.StreamId}: {ex.Message}");
                }
                finally
                {
                    lock (sync)
                        reservedTargetKeys.Remove(BuildKey(stop.SystemName, stop.Tgid));
                }
            }
        }

        /// <summary>
        /// Collects and removes active targets for a group into deferred stop work.
        /// </summary>
        /// <param name="group"></param>
        /// <param name="stops"></param>
        private void CollectAndClearStops(GroupRuntime group, List<StopWorkItem> stops)
        {
            foreach (ForwardTarget target in group.ActiveTargets.Values)
            {
                stops.Add(new StopWorkItem(target.SystemName, target.Tgid, target.StreamId, target.OutboundSourceId));
                string streamKey = BuildStreamKey(target.SystemName, target.Tgid, target.StreamId);
                outboundStreams.Remove(streamKey);
                recentlyEndedOutboundStreams[streamKey] = DateTime.UtcNow + LatePacketSuppressWindow;
                activeTargetKeys.Remove(target.MemberKey);
                reservedTargetKeys.Add(target.MemberKey);
            }

            group.ActiveTargets.Clear();
        }

        /// <summary>
        /// Normalizes an incoming membership document.
        /// </summary>
        /// <param name="memberships"></param>
        /// <returns></returns>
        private static Dictionary<string, GroupMembership> NormalizeMemberships(
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships,
            Dictionary<string, bool> oneWayModes)
        {
            Dictionary<string, bool> normalizedOneWay = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, bool> kvp in oneWayModes ?? new Dictionary<string, bool>())
                normalizedOneWay[kvp.Key] = kvp.Value;

            Dictionary<string, GroupMembership> normalized = new Dictionary<string, GroupMembership>();
            foreach (KeyValuePair<string, List<SettingsManager.PatchTalkgroupMember>> kvp in memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
            {
                List<PatchMember> members = (kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(m => !string.IsNullOrWhiteSpace(m?.SystemName) && !string.IsNullOrWhiteSpace(m?.Tgid))
                    .GroupBy(m => BuildKey(m.SystemName, m.Tgid))
                    .Select(g => new PatchMember
                    {
                        SystemName = g.First().SystemName.Trim(),
                        Tgid = g.First().Tgid.Trim()
                    })
                    .ToList();

                if (members.Count > 0)
                {
                    normalized[kvp.Key] = new GroupMembership
                    {
                        Members = members,
                        OneWay = normalizedOneWay.TryGetValue(kvp.Key, out bool oneWay) && oneWay
                    };
                }
            }

            return normalized;
        }

        /// <summary>
        /// Determines whether current runtime memberships equal incoming memberships.
        /// </summary>
        /// <param name="incoming"></param>
        /// <returns></returns>
        private bool MembershipsEqual(Dictionary<string, GroupMembership> incoming)
        {
            if (groups.Count != incoming.Count)
                return false;

            foreach (KeyValuePair<string, GroupMembership> kvp in incoming)
            {
                if (!groups.TryGetValue(kvp.Key, out GroupRuntime group))
                    return false;
                if (!MembersEqual(group.Members, kvp.Value.Members, group.OneWay))
                    return false;
                if (group.OneWay != kvp.Value.OneWay)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether two member lists are equal by normalized identity.
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="oneWay">Whether the first member identifies the source.</param>
        /// <returns></returns>
        private static bool MembersEqual(List<PatchMember> left, List<PatchMember> right, bool oneWay)
        {
            if (oneWay && left?.FirstOrDefault()?.Key != right?.FirstOrDefault()?.Key)
                return false;

            HashSet<string> leftKeys = new HashSet<string>((left ?? new List<PatchMember>()).Select(m => m.Key));
            HashSet<string> rightKeys = new HashSet<string>((right ?? new List<PatchMember>()).Select(m => m.Key));
            return leftKeys.SetEquals(rightKeys);
        }

        /// <summary>
        /// Determines whether a source member is valid for a group's mode.
        /// </summary>
        /// <param name="group"></param>
        /// <param name="sourceKey"></param>
        /// <returns></returns>
        private static bool IsEligibleSource(GroupRuntime group, string sourceKey)
        {
            if (group == null || string.IsNullOrWhiteSpace(sourceKey))
                return false;

            if (!group.Members.Any(m => m.Key == sourceKey))
                return false;

            if (!group.OneWay)
                return true;

            return group.Members.Count > 0 && group.Members[0].Key == sourceKey;
        }

        /// <summary>
        /// Builds normalized member key.
        /// </summary>
        private static string BuildKey(string systemName, string tgid)
        {
            return $"{(systemName ?? string.Empty).Trim().ToLowerInvariant()}|{(tgid ?? string.Empty).Trim()}";
        }

        /// <summary>
        /// Builds normalized stream key.
        /// </summary>
        private static string BuildStreamKey(string systemName, string tgid, uint streamId)
        {
            return $"{BuildKey(systemName, tgid)}|{streamId}";
        }

        /// <summary>
        /// Removes expired entries from recently ended outbound stream suppression.
        /// </summary>
        private void CleanupExpiredRecentlyEndedUnsafe()
        {
            DateTime now = DateTime.UtcNow;
            List<string> expired = recentlyEndedOutboundStreams
                .Where(kvp => kvp.Value <= now)
                .Select(kvp => kvp.Key)
                .ToList();

            foreach (string key in expired)
                recentlyEndedOutboundStreams.Remove(key);
        }

        /// <summary>
        /// Determines whether an active source has likely gone stale due to a missed call end.
        /// </summary>
        private static bool IsSourceStale(ActiveSource source, DateTime nowUtc)
        {
            if (source == null)
                return true;

            return nowUtc - source.LastActivityUtc > LatePacketSuppressWindow;
        }

    }
}
