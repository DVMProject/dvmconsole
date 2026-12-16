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

namespace dvmconsole
{
    /// <summary>
    /// Per-peer fallback for stalled login or heartbeat processing. Times are monotonic milliseconds.
    /// FNECore handles ordinary packet loss and reconnects before this fallback is needed.
    /// </summary>
    internal sealed class FneConnectionHealth
    {
        private static readonly TimeSpan LoginGrace = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan PongTimeout = TimeSpan.FromMinutes(2);

        private long lastProgressMs = Environment.TickCount64;
        private int lastAcked;

        /// <summary>Start a new grace period on a connection transition, not on each login retry.</summary>
        public void Reset(long nowMs, int acked = 0)
        {
            lastProgressMs = nowMs;
            lastAcked = acked;
        }

        /// <summary>Only received PONGs prove the return path is working. Sending is not progress.</summary>
        public bool ShouldRestart(long nowMs, bool started, bool connected, int sent, int acked, out string reason)
        {
            reason = string.Empty;
            TimeSpan elapsed = TimeSpan.FromMilliseconds(nowMs - lastProgressMs);
            if (!started || !connected)
            {
                if (elapsed < LoginGrace)
                    return false;

                string state = started ? "not connected" : "not started";
                reason = $"peer {state} after {elapsed.TotalSeconds:F0}s (login grace {LoginGrace.TotalSeconds:F0}s)";
                return true;
            }

            // FNECore clears the counters during relogin. A reset is not a reply.
            if (acked > lastAcked)
            {
                Reset(nowMs, acked);
                return false;
            }
            lastAcked = acked;

            if (elapsed < PongTimeout)
                return false;

            reason = $"no PONG progress for {elapsed.TotalSeconds:F0}s (sent={sent}, acked={acked})";
            return true;
        }
    }
}
