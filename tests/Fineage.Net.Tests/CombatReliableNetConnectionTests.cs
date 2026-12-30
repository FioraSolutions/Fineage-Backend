using System.Net;
using System.Net.Sockets;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol.Telemetry;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>BE-6 (#1426): reliable mailbox rejection policy through a real <see cref="NetConnection"/>.</summary>
public sealed class CombatReliableNetConnectionTests
{
    [Fact(Timeout = 15_000)]
    public async Task System_message_over_hard_limit_closes_the_connection()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var stripes = new NetFanoutStripes(stripeCount: 1, queueCapacity: 4);
        var (client, conn, frames) = await WirePairAsync(cts.Token, "combat-reject-close", readOutbound: false);
        using (client)
        await using (conn)
        {
            conn.BindPresence(1, 1);
            var handle = new ConnectionHandle(1, 1, conn);
            using var metrics = new MetricsCollector();
            long before = metrics.Snapshot().OutboundSlowClientDisconnect;
            byte[] heavy = new byte[40_000];
            for (int n = 0; n < 40; n++)
                stripes.EnqueueCritical(handle, NetOpcode.SystemMessage, heavy);

            var closed = Task.Run(async () =>
            {
                var buffer = new byte[4096];
                while (true)
                {
                    int n = await client.GetStream().ReadAsync(buffer, cts.Token);
                    if (n == 0)
                        return;
                }
            }, cts.Token);

            await closed.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);
            Assert.True(metrics.Snapshot().OutboundSlowClientDisconnect - before >= 1);
        }

        lock (frames)
            Assert.Empty(frames);
    }

    [Fact(Timeout = 15_000)]
    public async Task Forced_combat_visual_dropped_in_batch_does_not_close_and_later_frame_arrives()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var (client, conn, frames) = await WirePairAsync(cts.Token, "combat-batch-continue", readOutbound: true);
        using (client)
        await using (conn)
        {
            byte[] filler = new byte[30_000];
            Assert.True(conn.TrySend(NetOpcode.SystemMessage, filler));

            var batch = new List<OutboundFrame>
            {
                new(NetOpcode.MagicSkillUse, new byte[50_000], ForceMailboxReliable: true),
                new(NetOpcode.CreatureSay, [1, 2, 3, 4])
            };
            conn.SubmitOrderedBatch(batch);
            await WaitForOpcodeAsync(frames, NetOpcode.CreatureSay, cts.Token);

            Assert.True(conn.TrySend(NetOpcode.SystemMessage, [9]));
        }
    }

    static async Task<(TcpClient Client, NetConnection Server, List<PacketEnvelope> Frames)> WirePairAsync(
        CancellationToken ct,
        string endpoint,
        bool readOutbound)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accept = listener.AcceptTcpClientAsync(ct).AsTask();
        var client = new TcpClient { NoDelay = true };
        if (!readOutbound)
            client.ReceiveBufferSize = 4096;
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint!, ct);
        var serverSide = await accept;
        listener.Stop();
        NetServerSession session = NetServerTestPeer.OpenAuthenticated(
            serverSide,
            endpoint: endpoint,
            inboxCapacity: 8,
            outboundCapacity: 8);
        NetConnection conn = session.Connection;
        var frames = new List<PacketEnvelope>();
        if (readOutbound)
        {
            _ = Task.Run(async () =>
            {
                var stream = client.GetStream();
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        PacketEnvelope? frame = await NetFraming.ReadAsync(stream, ct);
                        if (frame == null)
                            break;
                        lock (frames)
                            frames.Add(frame);
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, ct);
        }

        return (client, conn, frames);
    }

    static async Task WaitForOpcodeAsync(List<PacketEnvelope> frames, ushort opcode, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            lock (frames)
            {
                if (frames.Any(f => f.Opcode == opcode))
                    return;
            }

            await Task.Delay(10, ct);
        }

        throw new Xunit.Sdk.XunitException($"timed out waiting for opcode 0x{opcode:X}");
    }
}