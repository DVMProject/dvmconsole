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

using System.Net;
using System.Net.Sockets;
using dvmconsole;
using fnecore;

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

// Simulate Console's 30 second polls with two healthy peers and one silent peer.
var gap = new FneConnectionHealth();
var intermittent = new FneConnectionHealth();
var silent = new FneConnectionHealth();
gap.Reset(0);
intermittent.Reset(0);
silent.Reset(0);
for (int i = 0; i < 20; i++)
{
    long now = i * 30_000;
    Check(!gap.ShouldRestart(now, true, true, 29 + 6*i, 25 + 6*i, out string reason), reason);
    Check(!intermittent.ShouldRestart(now, true, true, 6*i, 5*i, out reason), reason);
    bool restart = silent.ShouldRestart(now, true, true, 6*i, 0, out reason);
    Check(restart == (i >= 4), $"Unexpected silence decision at {now}: {reason}");
    if (restart)
        Check(reason.Contains("no PONG"), "Missing timeout reason");
}

// Recheck on the Dispatcher must not execute a stale restart after a late reply.
Check(!silent.ShouldRestart(570_001, true, true, 114, 1, out _), "Late PONG ignored");
silent.Reset(600_000);
Check(!silent.ShouldRestart(629_999, true, false, 0, 0, out _), "No login grace");
Check(silent.ShouldRestart(630_000, true, false, 0, 0, out _), "Stalled login ignored");
silent.Reset(631_000);
Check(!silent.ShouldRestart(750_999, true, true, 0, 0, out _), "Reconnected peer inherited silence");
Check(silent.ShouldRestart(751_000, true, true, 0, 0, out _), "Stalled sender ignored");
gap.Reset(600_000, 100);
Check(gap.ShouldRestart(720_000, true, true, 0, 0, out _), "Counter reset mistaken for a PONG");
Console.WriteLine("PASS: Console gap, intermittent loss, silence, isolation, grace and late replies");

// Exercise the actual receive and maintenance loops without starting WPF or reading a codeplug.
await Task.WhenAll(RunPeerAsync(1001, false), RunPeerAsync(1002, true));

static async Task RunPeerAsync(uint id, bool loseContact)
{
    using var master = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
    var peer = new TestPeer(id, (IPEndPoint)master.Client.LocalEndPoint!);
    int connections = 0;
    peer.PeerConnected += (_, _) => Interlocked.Increment(ref connections);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(70));

    async Task<IPEndPoint> Expect(byte function)
    {
        UdpReceiveResult packet = await master.ReceiveAsync(timeout.Token);
        var header = new RtpFNEHeader();
        Check(header.Decode(packet.Buffer) && header.Function == function && header.PeerID == id,
            $"Peer {id}: expected opcode {function:X2}, got {header.Function:X2}");
        return packet.RemoteEndPoint;
    }

    async Task Login()
    {
        foreach (byte function in new[] { Constants.NET_FUNC_RPTL, Constants.NET_FUNC_RPTK, Constants.NET_FUNC_RPTC })
        {
            IPEndPoint endpoint = await Expect(function);
            await master.SendAsync(peer.Reply(Constants.NET_FUNC_ACK, id), endpoint);
        }
    }

    peer.Start();
    try
    {
        await Login();
        int acked = 0;
        for (int sent = 1; sent <= 35; sent++)
        {
            IPEndPoint endpoint = await Expect(Constants.NET_FUNC_PING);
            if (sent is not (3 or 10 or 16 or 22 or 31 or 33))
            {
                await master.SendAsync(peer.Reply(Constants.NET_FUNC_PONG, id), endpoint);
                acked++;
            }
            if (sent == 29 || sent == 35)
            {
                Check(SpinWait.SpinUntil(() => peer.PingsAcked == acked && peer.PingsSent == sent, 900),
                    $"Peer {id}: expected {sent}/{acked}, got {peer.PingsSent}/{peer.PingsAcked}");
                Console.WriteLine($"PASS: peer {id} connected at {sent}/{acked}");
            }
        }

        if (loseContact)
        {
            // Drop replies. A stray PONG addressed to another peer must not restart the timer.
            for (int i = 0; i < 6; i++)
            {
                IPEndPoint endpoint = await Expect(Constants.NET_FUNC_PING);
                if (i == 2)
                    await master.SendAsync(peer.Reply(Constants.NET_FUNC_PONG, id + 1), endpoint);
            }
            await Login();
            Check(peer.TimeoutLogged, "Missing consecutive heartbeat timeout reason");
        }
        for (int i = 0; i < (loseContact ? 2 : 11); i++)
        {
            IPEndPoint endpoint = await Expect(Constants.NET_FUNC_PING);
            await master.SendAsync(peer.Reply(Constants.NET_FUNC_PONG, id), endpoint);
        }
        Check(connections == (loseContact ? 2 : 1), $"Unexpected connection count for {id}: {connections}");
        Check(SpinWait.SpinUntil(() => peer.PingsAcked == (loseContact ? 2 : 40), 900),
            $"Peer {id}: PONGs did not resume");
        Console.WriteLine($"PASS: peer {id} completed with {connections} login(s)");
    }
    finally
    {
        peer.Stop();
    }
}

sealed class TestPeer : FnePeer
{
    public volatile bool TimeoutLogged;

    public TestPeer(uint id, IPEndPoint endpoint) : base("Loopback", id, endpoint)
    {
        Passphrase = "loopback";
        Information = new PeerInformation { Details = new PeerDetails { Identity = "TEST" } };
        PingTime = 1;
        LogLevel = LogLevel.WARNING;
        Logger = (level, message) =>
        {
            if (level == LogLevel.WARNING)
            {
                if (message.Contains("6 consecutive unanswered ping intervals"))
                    TimeoutLogged = true;
                Console.WriteLine(message);
            }
        };
    }

    public byte[] Reply(byte function, uint id)
    {
        return WriteFrame(new byte[10], id, 1234, CreateOpcode(function), 0, 1);
    }
}
