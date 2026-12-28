using System.Net;
using System.Net.Sockets;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Interlude <c>PartySmallWindowAll(watcher, party)</c> writes <c>memberCount - 1</c> rows and skips the member it
/// is addressed to, so a party window only ever lists the <b>other</b> members. These cases pin that on the wire:
/// a two-man party sends each member one row (the other one), never two.
/// </summary>
public sealed class NetPartyRosterWireTests
{
    const int Leader = 101;
    const int Member = 202;

    [Fact]
    public async Task A_two_man_roster_gives_each_member_only_the_other_row()
    {
        await using var stripes = new NetFanoutStripes(stripeCount: 1, queueCapacity: 32);
        var hub = new NetPresenceHub(stripes);
        using var leaderPeer = new Pair();
        using var memberPeer = new Pair();
        hub.Register(Leader, leaderPeer.Connection, EntityId.FromObjectId(Leader, 1u));
        hub.Register(Member, memberPeer.Connection, EntityId.FromObjectId(Member, 1u));

        var world = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled).World;
        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(world, ids, hub, _ => 300, _ => 0);
        var publisher = new NetWorldEventPublisher(world, ids, hub, knownlist, _ => 300, _ => 0);
        ((IWorldEventPublisher)publisher).FanoutPartyMemberList(
            [Leader, Member],
            new PartyMemberListMsg
            {
                LeaderObjectId = Leader,
                PartyId = 7,
                Members =
                [
                    Row(Leader, "Leader"),
                    Row(Member, "Member")
                ]
            });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        PartyMemberListNetMsg toLeader = await ReadRosterAsync(leaderPeer.Client, cts.Token);
        PartyMemberListNetMsg toMember = await ReadRosterAsync(memberPeer.Client, cts.Token);

        // Each side sees exactly the other player, never itself.
        Assert.Equal([Member], toLeader.Members.Select(m => m.ObjectId));
        Assert.Equal([Leader], toMember.Members.Select(m => m.ObjectId));

        // The leader id stays absolute even for the watcher that has no row of its own.
        Assert.Equal(Leader, toLeader.LeaderObjectId);
        Assert.Equal(Leader, toMember.LeaderObjectId);
        Assert.Equal(7, toMember.PartyId);
    }

    [Fact]
    public async Task An_empty_roster_reaches_every_watcher_so_windows_close()
    {
        await using var stripes = new NetFanoutStripes(stripeCount: 1, queueCapacity: 32);
        var hub = new NetPresenceHub(stripes);
        using var leaderPeer = new Pair();
        using var memberPeer = new Pair();
        hub.Register(Leader, leaderPeer.Connection, EntityId.FromObjectId(Leader, 1u));
        hub.Register(Member, memberPeer.Connection, EntityId.FromObjectId(Member, 1u));

        var world = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled).World;
        var ids = new EntityIdMap();
        var knownlist = new NetKnownlistFanout(world, ids, hub, _ => 300, _ => 0);
        var publisher = new NetWorldEventPublisher(world, ids, hub, knownlist, _ => 300, _ => 0);
        ((IWorldEventPublisher)publisher).FanoutPartyMemberList(
            [Leader, Member],
            new PartyMemberListMsg { LeaderObjectId = 0, PartyId = 0, Members = [] });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        PartyMemberListNetMsg toLeader = await ReadRosterAsync(leaderPeer.Client, cts.Token);
        PartyMemberListNetMsg toMember = await ReadRosterAsync(memberPeer.Client, cts.Token);

        Assert.Empty(toLeader.Members);
        Assert.Empty(toMember.Members);
    }

    [Fact]
    public void The_per_recipient_body_drops_exactly_one_row()
    {
        var list = new PartyMemberListMsg
        {
            LeaderObjectId = Leader,
            PartyId = 7,
            Members = [Row(Leader, "Leader"), Row(Member, "Member"), Row(303, "Third")]
        };

        PartyMemberListNetMsg body = NetWorldEventPublisher.ToNetPartyMemberList(list, Member);

        Assert.Equal([Leader, 303], body.Members.Select(m => m.ObjectId));
        Assert.Equal("Leader", body.Members[0].Name);
        Assert.Equal(44, body.Members[0].MaxCp);
    }

    static PartyMemberEntryMsg Row(int objectId, string name) => new()
    {
        ObjectId = objectId,
        Name = name,
        ClassId = 0,
        Level = 1,
        CurHp = 9,
        MaxHp = 9,
        CurMp = 9,
        MaxMp = 9,
        CurCp = 44,
        MaxCp = 44
    };

    static async Task<PartyMemberListNetMsg> ReadRosterAsync(TcpClient client, CancellationToken ct)
    {
        PacketEnvelope? frame = await NetFraming.ReadAsync(client.GetStream(), ct);
        Assert.NotNull(frame);
        Assert.Equal(NetOpcode.PartyMemberList, frame!.Opcode);
        return NetCodec.DecodePartyMemberList(frame.Payload);
    }

    sealed class Pair : IDisposable
    {
        readonly TcpListener _listener;
        readonly NetServerSession _session;

        public Pair()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Client = new TcpClient();
            Client.Connect((IPEndPoint)_listener.LocalEndpoint!);
            TcpClient serverSide = _listener.AcceptTcpClient();
            _session = NetServerTestPeer.OpenAuthenticated(serverSide, inboxCapacity: 8);
            Connection = _session.Connection;
        }

        public TcpClient Client { get; }
        public NetConnection Connection { get; }

        public void Dispose()
        {
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Client.Dispose();
            _listener.Stop();
        }
    }
}
