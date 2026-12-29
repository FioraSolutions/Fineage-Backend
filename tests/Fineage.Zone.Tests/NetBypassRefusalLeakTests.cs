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
[Collection(nameof(NetOutboundTraceCollection))]
public sealed class NetBypassRefusalLeakTests
{
    const int LotterySellerObjectId = 88_091;
    const int LotterySellerNpcId = 30_991;
    const int UnknownUserCommandId = 99_999;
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
        List<int> lines = SystemMessageLines(bench, player.ObjectId);
        Assert.Equal([LotteryProtocol.NotEnoughAdena], lines);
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
        Assert.Empty(SystemMessageLines(bench, player.ObjectId));
    }

    [Fact]
    public async Task Malformed_bypass_command_sends_no_system_message_and_no_reject()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("bad1513", "Bad1513");

        var rejects = new List<RejectMsg>();
        var handler = new CharacterActionPacketHandler(bench.World,
            (_, _, _, _) =>
            {
                rejects.Add(new RejectMsg());
                return Task.CompletedTask;
            });

        using var wire = new LoopbackConnection(helloCompleted: true);
        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.BypassRequest,
            Payload = NetCodec.EncodeBypassRequest(new BypassRequestNetMsg
            {
                NpcObjectId = 1,
                Command = "not_a_valid_npc_bypass"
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
        Assert.Empty(SystemMessageLines(bench, player.ObjectId));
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
    public async Task Refused_user_command_sends_no_reject_packet()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("ucmd1513", "Ucmd1513");

        var outbound = new List<ushort>();
        var previousTrace = NetConnection.OutboundTrace;
        NetConnection.OutboundTrace = (_, env) => outbound.Add(env.Opcode);

        try
        {
            var userHandler = new UserCommandPacketHandler(bench.World);
            using var wire = new LoopbackConnection(helloCompleted: true);
            var envelope = new PacketEnvelope
            {
                Opcode = NetOpcode.BypassUserCmd,
                Payload = NetCodec.EncodeBypassUserCmd(new BypassUserCmdNetMsg { CommandId = UnknownUserCommandId })
            };

            var task = userHandler.OnBypassAsync(wire.Connection, player.Session, envelope, Ct);
            bench.World.RunSimulationStep();
            await task;

            Assert.DoesNotContain(NetOpcode.Reject, outbound);
        }
        finally
        {
            NetConnection.OutboundTrace = previousTrace;
        }
    }

    [Fact]
    public async Task Unsupported_panel_action_logs_refusal_and_sends_no_reject()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("act1513", "Act1513");

        int rejectCount = 0;
        var handler = new ShortcutActionPacketHandler(bench.World,
            (_, _, _, _) =>
            {
                rejectCount++;
                return Task.CompletedTask;
            });

        const int unsupportedActionId = 99_999;
        var envelope = new PacketEnvelope
        {
            Opcode = NetOpcode.RequestActionUse,
            Payload = NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = unsupportedActionId })
        };

        ZoneGameplayIngressRefusal.ClearLogBudgetForTests();
        await handler.OnActionUseAsync(null!, player.Session, envelope, Ct);

        Assert.Equal(0, rejectCount);
        string expected =
            ZoneGameplayIngressRefusal.FormatActionRefusalLog(player.Session, unsupportedActionId, ActionProtocol.Unsupported);
        Assert.Equal(
            $"action refused session={player.Session.WireSessionId} object={player.ObjectId} actionId={unsupportedActionId} code={ActionProtocol.Unsupported}",
            expected);
    }

    [Fact]
    public async Task Bypass_refusal_log_sanitizes_control_characters_in_command()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("log1513a", "Log1513a");
        player.Session.WireSessionId = 3;

        string line = ZoneGameplayIngressRefusal.FormatBypassRefusalLog(
            player.Session,
            npcObjectId: 9,
            command: "npc_9_chat\r\ninjected",
            code: NpcHtmlProtocol.HtmlAction);
        Assert.Contains("command=[control_chars]", line);
        Assert.DoesNotContain("\r", line);
        Assert.DoesNotContain("\n", line);
    }

    [Fact]
    public void Bypass_refusal_log_is_rate_limited_per_object_and_code()
    {
        const int objectId = 77;
        ZoneGameplayIngressRefusal.ClearLogBudgetForTests();
        Assert.True(ZoneGameplayIngressRefusal.WouldLog(objectId, NpcHtmlProtocol.HtmlAction));
        Assert.False(ZoneGameplayIngressRefusal.WouldLog(objectId, NpcHtmlProtocol.HtmlAction));
        Assert.True(ZoneGameplayIngressRefusal.WouldLog(objectId, "range"));
    }

    [Fact]
    public async Task Bypass_refusal_log_includes_structured_session_npc_and_code_fields()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer player = await bench.EnterAsync("log1513b", "Log1513b");
        player.Session.WireSessionId = 12;

        string line = ZoneGameplayIngressRefusal.FormatBypassRefusalLog(
            player.Session,
            100,
            "npc_100_Loto 6",
            LotteryProtocol.Picks);
        Assert.Contains("session=12", line);
        Assert.Contains($"object={player.ObjectId}", line);
        Assert.Contains("npc=100", line);
        Assert.Contains($"code={LotteryProtocol.Picks}", line);
        Assert.Contains("command=npc_100_Loto 6", line);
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