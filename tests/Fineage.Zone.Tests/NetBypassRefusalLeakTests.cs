using System.Net;
using System.Net.Sockets;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone.Lottery;
using Fineage.Zone.Net;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1513: game-level bypass failures must not fan <c>Reject</c> frames whose <c>Message</c> echoes internal codes
/// (the Unity client prints unknown reject messages verbatim in SystemChat).
/// </summary>
public sealed class NetBypassRefusalLeakTests
{
    const int LotterySellerObjectId = 88_091;
    const int LotterySellerNpcId = 30_991;
    static readonly CancellationToken Ct = CancellationToken.None;
    static readonly DateTimeOffset LotteryStart = new(2027, 1, 13, 12, 0, 0, TimeSpan.Zero);

    static List<int> SystemMessageLines(WorldBench bench, int objectId) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(a => ((IReadOnlyList<int>)a[0]!).Contains(objectId))
            .Select(a => ((SystemMessageMsg)a[1]!).Id)
            .ToList();

    static (WorldBench Bench, MutableClock Clock) OpenLotteryBench()
    {
        var clock = new MutableClock { Now = LotteryStart };
        const string mapId = "lottery_flat";
        var spawns = Spawns.Merchant(
            LotterySellerObjectId,
            LotterySellerNpcId,
            npcType: "Folk",
            title: "",
            mapId: mapId);
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            spawns: spawns,
            mapId: mapId,
            html: NpcHtmlCatalog.LoadDefault(),
            bypasses: BypassRegistry.CreateDefault(NpcHtmlCatalog.LoadDefault()));
        bench.World.UseLottery(new LotteryBoard(LotteryStart.ToUnixTimeMilliseconds()));
        return (bench, clock);
    }

    [Fact]
    public async Task Lottery_confirm_without_adena_sends_retail_message_only_not_reject()
    {
        (WorldBench bench, _) = OpenLotteryBench();
        BenchPlayer player = await bench.EnterAsync("lot1513", "Lot1513", items: [new StoredItem(57, 1_999, -1)]);

        player.Session.HtmlActions.RecordPage(
            HtmlActionScope.NpcHtml,
            LotterySellerObjectId,
            "<button action=\"bypass -h npc_%objectId%_Loto 22\"></button>");

        Assert.Null(bench.World.Loto(player.Session, 1));
        Assert.Null(bench.World.Loto(player.Session, 2));
        Assert.Null(bench.World.Loto(player.Session, 3));
        Assert.Null(bench.World.Loto(player.Session, 4));
        Assert.Null(bench.World.Loto(player.Session, 5));

        var rejects = new List<RejectMsg>();
        var handler = new CharacterActionPacketHandler(bench.World,
            (_, code, message, _) =>
            {
                rejects.Add(new RejectMsg { Code = code, Message = message });
                return Task.CompletedTask;
            });

        using var wire = new LoopbackConnection(helloCompleted: true);

        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.BypassRequest,
            Payload = NetCodec.EncodeBypassRequest(new BypassRequestNetMsg
            {
                NpcObjectId = LotterySellerObjectId,
                Command = $"npc_{LotterySellerObjectId}_Loto {LotteryProtocol.PageConfirm}"
            })
        };

        var bypassTask = handler.OnBypassAsync(
            wire.Connection,
            player.Session,
            EntityId.FromObjectId(player.ObjectId, 0),
            envelope,
            Ct);
        bench.World.RunSimulationStep();
        await bypassTask;

        Assert.Empty(rejects);
        Assert.Contains(LotteryProtocol.NotEnoughAdena, SystemMessageLines(bench, player.ObjectId));
        foreach (RejectMsg reject in rejects)
        {
            Assert.DoesNotContain("Bypass", reject.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("refused:", reject.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Html_action_gate_bypass_failure_is_silent_on_the_wire()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("html1513", "Html1513");

        var rejects = new List<RejectMsg>();
        var handler = new CharacterActionPacketHandler(bench.World,
            (_, code, message, _) =>
            {
                rejects.Add(new RejectMsg { Code = code, Message = message });
                return Task.CompletedTask;
            });
        using var wire = new LoopbackConnection(helloCompleted: true);

        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.BypassRequest,
            Payload = NetCodec.EncodeBypassRequest(new BypassRequestNetMsg
            {
                NpcObjectId = 1,
                Command = "npc_1_Chat 1"
            })
        };

        var bypassTask = handler.OnBypassAsync(
            wire.Connection,
            player.Session,
            EntityId.FromObjectId(player.ObjectId, 0),
            envelope,
            Ct);
        bench.World.RunSimulationStep();
        await bypassTask;

        Assert.Empty(rejects);
    }

    [Fact]
    public async Task Bypass_before_hello_is_still_a_protocol_error_not_swallowed()
    {
        using var wire = new LoopbackConnection(helloCompleted: false);

        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("proto1513", "Proto1513");

        var handler = new CharacterActionPacketHandler(bench.World,
            (_, _, _, _) => Task.CompletedTask);

        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.BypassRequest,
            Payload = NetCodec.EncodeBypassRequest(new BypassRequestNetMsg
            {
                NpcObjectId = 1,
                Command = "Chat 1"
            })
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.OnBypassAsync(
                wire.Connection,
                player.Session,
                EntityId.FromObjectId(player.ObjectId, 0),
                envelope,
                Ct));
    }

    [Fact]
    public async Task Unsupported_panel_action_reject_carries_no_internal_detail_message()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("act1513", "Act1513");

        string? message = null;
        var handler = new ShortcutActionPacketHandler(bench.World,
            (_, _, msg, _) =>
            {
                message = msg;
                return Task.CompletedTask;
            });

        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.RequestActionUse,
            Payload = NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 99_999 })
        };

        await handler.OnActionUseAsync(null!, player.Session, envelope, Ct);
        Assert.Equal("", message);
    }

    [Fact]
    public void Bypass_refusal_catalog_lists_silent_gate_codes_not_retail_lottery_adena()
    {
        Assert.Contains(NpcHtmlProtocol.HtmlAction, BypassRefusalWithoutRetailMessage.Codes);
        Assert.Contains("range", BypassRefusalWithoutRetailMessage.Codes);
        Assert.DoesNotContain(LotteryProtocol.Adena, BypassRefusalWithoutRetailMessage.Codes);
    }

    /// <summary>Loopback <see cref="NetConnection"/> for packet-handler tests.</summary>
    sealed class LoopbackConnection : IDisposable
    {
        readonly TcpListener _listener;
        readonly NetServerSession _session;

        public LoopbackConnection(bool helloCompleted)
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Client = new TcpClient();
            Client.Connect((IPEndPoint)_listener.LocalEndpoint!);
            TcpClient serverSide = _listener.AcceptTcpClient();
            _session = helloCompleted
                ? NetServerTestPeer.OpenAuthenticated(serverSide, inboxCapacity: 8)
                : NetServerTestPeer.Open(serverSide, inboxCapacity: 8);
            Connection = _session.Connection;
            if (helloCompleted)
                Connection.HelloCompleted = true;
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