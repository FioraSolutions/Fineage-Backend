using System.Net;
using System.Net.Sockets;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// PR #1432 regression: spawn encoding must happen on the simulation thread; the fan-out dispatcher only delivers
/// prepared snapshots.
/// </summary>
[Collection(nameof(NetOutboundTraceCollection))]
public sealed class KnownlistDiffLiveSimulationTests
{
    [Fact]
    public async Task Running_simulation_delivers_both_knownlist_spawns_via_fanout_dispatcher()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        int mob1 = kit.World.SpawnMonsterAt(20001, player.X + 120, player.Y, player.Z).ObjectId;
        int mob2 = kit.World.SpawnMonsterAt(20001, player.X + 140, player.Y, player.Z).ObjectId;

        var hub = new NetPresenceHub();
        await using var conn = await PresenceLoopback.OpenAsync();
        hub.Register(player.ObjectId, conn.Connection, EntityId.FromObjectId(player.ObjectId, 1u));

        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(kit.World, ids, hub, _ => 300, _ => 300);
        kit.World.NetBridge = new NetWorldEventPublisher(kit.World, ids, hub, knownlist, _ => 300, _ => 300);

        var spawns = new List<PacketEnvelope>();
        NetConnection connection = conn.Connection;
        var previousTrace = NetConnection.OutboundTrace;
        NetConnection.OutboundTrace = (c, env) =>
        {
            if (!ReferenceEquals(c, connection))
                return;
            if (env.Opcode == NetOpcode.EntitySpawn)
                spawns.Add(env);
        };

        using var stop = new CancellationTokenSource();
        kit.World.StartSimulation(stop.Token);
        try
        {
            Assert.True(
                SpinWait.SpinUntil(() => kit.World.SimulationTicks.Tick > 0, TimeSpan.FromSeconds(10)),
                "simulation did not start");

            var err = kit.World.RunOnWorldThread(() =>
            {
                try
                {
                    kit.World.NetBridge!.FanoutKnownlistDiff(player.ObjectId, [mob1, mob2], []);
                    return (string?)null;
                }
                catch (Exception ex)
                {
                    return ex.ToString();
                }
            });
            Assert.Null(err);

            Assert.True(
                SpinWait.SpinUntil(
                    () => kit.World.IsFanoutDispatcherIdle && hub.IsOutboundDrained(player.ObjectId),
                    TimeSpan.FromSeconds(10)),
                "fan-out did not drain");
        }
        finally
        {
            NetConnection.OutboundTrace = previousTrace;
            stop.Cancel();
            try
            {
                await kit.World.WaitSimulationAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (Exception ex) when (ex is OperationCanceledException or AggregateException { InnerException: OperationCanceledException })
            {
            }
        }

        Assert.Equal(2, spawns.Count);
        Assert.Equal(2, knownlist.LastSpawnCount);
    }

    sealed class PresenceLoopback : IAsyncDisposable
    {
        readonly TcpListener _listener;
        readonly TcpClient _client;
        readonly NetServerSession _session;

        PresenceLoopback(TcpListener listener, TcpClient client, NetServerSession session)
        {
            _listener = listener;
            _client = client;
            _session = session;
            Connection = session.Connection;
        }

        public NetConnection Connection { get; }

        public static async Task<PresenceLoopback> OpenAsync()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            var serverSide = listener.AcceptTcpClient();
            var session = NetServerTestPeer.OpenAuthenticated(serverSide, inboxCapacity: 256);
            return new PresenceLoopback(listener, client, session);
        }

        public async ValueTask DisposeAsync()
        {
            await _session.DisposeAsync();
            _client.Dispose();
            _listener.Stop();
        }
    }
}