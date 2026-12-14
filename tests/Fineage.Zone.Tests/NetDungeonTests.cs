using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Dungeons;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Catacombs and necropolises over Net: the cabal gate that refuses an unregistered visitor, a member entering
/// and leaving, the validation kick that clears the losers, the recruiting kick, and the adena fee. The world
/// runs on <see cref="WorldBench"/>, so these assert the recorded
/// <see cref="Fineage.Zone.World.IWorldEventPublisher"/> fanout rather than MessagePack frames.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetDungeonTests
{
    static readonly DateTimeOffset Start = new(2026, 10, 26, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Unregistered_visitor_is_refused_and_a_member_enters_then_exits()
    {
        var clock = new MutableGameClock(Start);
        DungeonCatalog catalog = DungeonCatalog.LoadDefault();
        Assert.True(catalog.TryGet(1, out var sacrifice));
        var bench = World(clock, catalog);
        BenchPlayer outsider = await bench.EnterAsync("gate", "Out", classId: 1);
        BenchPlayer member = await bench.EnterAsync("gate2", "In", classId: 1);
        await AdvanceAsync(bench, clock);

        int originX = outsider.Session.X;
        Assert.Equal(
            DungeonProtocol.Cabal,
            await outsider.World.TryDungeonAsync(outsider.Session, Enter(1), CancellationToken.None));
        Assert.Equal(originX, outsider.Session.X);
        var refused = LastSystemMessage(bench);
        Assert.Equal(DungeonProtocol.GateRefusedMessage, refused.Id);
        Assert.Equal(DungeonProtocol.GateRefusedText, refused.Text);

        Assert.Null(await member.World.TrySevenSignsActionAsync(
            member.Session, Join(SevenSignsCabal.Dusk, SevenSignsSeal.Avarice), CancellationToken.None));
        Assert.Null(await member.World.TryDungeonAsync(member.Session, Enter(1), CancellationToken.None));
        Assert.Equal(sacrifice.EntranceX, member.Session.X);
        Assert.Equal(sacrifice.EntranceY, member.Session.Y);
        Assert.Equal(sacrifice.EntranceZ, member.Session.Z);
        Assert.Equal(1, bench.World.PlayerDungeonId(member.ObjectId));

        var entered = LastDungeon(bench);
        Assert.True(entered.Inside);
        Assert.Equal(DungeonProtocol.ActionEnter, entered.Action);
        Assert.Equal(sacrifice.Id, entered.DungeonId);
        Assert.Equal(sacrifice.EntranceX, entered.X);

        Assert.Null(await bench.World.TryDungeonAsync(member.Session, new DungeonEnterRequestMsg
        {
            DungeonId = 1,
            Action = DungeonProtocol.ActionExit
        }, CancellationToken.None));
        Assert.Equal(sacrifice.ExitX, member.Session.X);
        Assert.Equal(0, bench.World.PlayerDungeonId(member.ObjectId));
        var left = LastDungeon(bench);
        Assert.False(left.Inside);
        Assert.Equal(DungeonProtocol.ActionExit, left.Action);
        Assert.Equal(sacrifice.ExitX, left.X);
    }

    [Fact]
    public async Task Wrong_cabal_during_seal_validation_is_refused_at_the_gate()
    {
        var clock = new MutableGameClock(Start);
        var bench = World(clock, DungeonCatalog.LoadDefault());
        BenchPlayer dawn = await bench.EnterAsync("gate", "Dawn", classId: 1);
        BenchPlayer dusk = await bench.EnterAsync("gate2", "Dusk", classId: 1);
        await AdvanceAsync(bench, clock);

        Assert.Null(await bench.World.TryGrantItemAsync(dusk.Session, SevenSignsProtocol.RedSealStoneId, 2, CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            dusk.Session, Join(SevenSignsCabal.Dusk, SevenSignsSeal.Avarice), CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(dusk.Session, new SevenSignsActionRequestMsg
        {
            Action = SevenSignsProtocol.ActionContribute,
            RedStones = 2
        }, CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            dawn.Session, Join(SevenSignsCabal.Dawn, SevenSignsSeal.Strife), CancellationToken.None));

        await AdvanceAsync(bench, clock);
        await AdvanceAsync(bench, clock);
        Assert.Equal(SevenSignsPeriod.SealValidation, bench.World.SevenSigns.Period);

        int dawnX = dawn.Session.X;
        bench.Rec.Calls.Clear();
        Assert.Equal(
            DungeonProtocol.Dusk,
            await dawn.World.TryDungeonAsync(dawn.Session, Enter(1), CancellationToken.None));
        Assert.Equal(dawnX, dawn.Session.X);
        var refusalIds = bench.Rec.Of("FanoutSystemMessage")
            .Select(c => ((SystemMessageMsg)c[1]!).Id)
            .ToList();
        Assert.Contains(DungeonProtocol.DuskOnlyMessage, refusalIds);
        Assert.Contains(DungeonProtocol.GateRefusedMessage, refusalIds);

        Assert.Null(await dusk.World.TryDungeonAsync(dusk.Session, Enter(1), CancellationToken.None));
        Assert.Equal(1, bench.World.PlayerDungeonId(dusk.ObjectId));
    }

    [Fact]
    public async Task Validation_kicks_the_losing_cabal_and_leaves_the_seal_owner()
    {
        var clock = new MutableGameClock(Start);
        DungeonCatalog catalog = DungeonCatalog.LoadDefault();
        Assert.True(catalog.TryGet(1, out var sacrifice));
        var bench = World(clock, catalog);
        BenchPlayer dusk = await bench.EnterAsync("gate", "Dusk", classId: 1);
        BenchPlayer dawn = await bench.EnterAsync("gate2", "Dawn", classId: 1);
        await AdvanceAsync(bench, clock);

        Assert.Null(await bench.World.TryGrantItemAsync(dusk.Session, SevenSignsProtocol.RedSealStoneId, 1, CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            dusk.Session, Join(SevenSignsCabal.Dusk, SevenSignsSeal.Avarice), CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(dusk.Session, new SevenSignsActionRequestMsg
        {
            Action = SevenSignsProtocol.ActionContribute,
            RedStones = 1
        }, CancellationToken.None));
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            dawn.Session, Join(SevenSignsCabal.Dawn, SevenSignsSeal.Strife), CancellationToken.None));
        Assert.Null(await bench.World.TryDungeonAsync(dusk.Session, Enter(1), CancellationToken.None));
        Assert.Null(await bench.World.TryDungeonAsync(dawn.Session, Enter(1), CancellationToken.None));

        await AdvanceAsync(bench, clock);
        Assert.Equal(SevenSignsPeriod.Results, bench.World.SevenSigns.Period);
        Assert.Equal(1, bench.World.PlayerDungeonId(dawn.ObjectId));
        Assert.Equal(1, bench.World.PlayerDungeonId(dusk.ObjectId));

        await AdvanceAsync(bench, clock);
        Assert.Equal(SevenSignsPeriod.SealValidation, bench.World.SevenSigns.Period);
        Assert.Equal(0, bench.World.PlayerDungeonId(dawn.ObjectId));
        Assert.Equal(1, bench.World.PlayerDungeonId(dusk.ObjectId));
        Assert.Equal(sacrifice.ExitX, dawn.Session.X);
        Assert.Equal(sacrifice.EntranceX, dusk.Session.X);

        var kicked = LastDungeon(bench);
        Assert.Equal(DungeonProtocol.ActionKick, kicked.Action);
        Assert.False(kicked.Inside);
        Assert.Equal(DungeonProtocol.KickedValidationMessage, LastSystemMessage(bench).Id);

        // The winner keeps the instance, so the last dungeon frame stays the one that took it inside.
        Assert.Contains(bench.Rec.Of("FanoutDungeonEntered"), call =>
            Assert.IsAssignableFrom<IReadOnlyList<int>>(call[0]).Contains(dawn.ObjectId) == false);
    }

    [Fact]
    public async Task Recruiting_after_validation_kicks_everyone_who_is_still_inside()
    {
        var clock = new MutableGameClock(Start);
        DungeonCatalog catalog = DungeonCatalog.LoadDefault();
        Assert.True(catalog.TryGet(9, out var heretics));
        var bench = World(clock, catalog);
        BenchPlayer member = await bench.EnterAsync("gate", "Stay", classId: 1);
        await AdvanceAsync(bench, clock);
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            member.Session, Join(SevenSignsCabal.Dawn, SevenSignsSeal.Gnosis), CancellationToken.None));
        Assert.Null(await bench.World.TryDungeonAsync(member.Session, Enter(9), CancellationToken.None));

        await AdvanceAsync(bench, clock);
        await AdvanceAsync(bench, clock);
        Assert.Equal(SevenSignsPeriod.SealValidation, bench.World.SevenSigns.Period);
        Assert.Equal(9, bench.World.PlayerDungeonId(member.ObjectId));

        bench.Rec.Calls.Clear();
        await AdvanceAsync(bench, clock);
        Assert.Equal(SevenSignsPeriod.Recruiting, bench.World.SevenSigns.Period);
        Assert.Equal(0, bench.World.PlayerDungeonId(member.ObjectId));
        Assert.Equal(heretics.ExitX, member.Session.X);
        Assert.Equal(DungeonProtocol.KickedUnsignedMessage, LastSystemMessage(bench).Id);
        Assert.Equal(DungeonProtocol.ActionKick, LastDungeon(bench).Action);
    }

    [Fact]
    public async Task A_configured_adena_fee_is_taken_once()
    {
        var clock = new MutableGameClock(Start);
        var catalog = new DungeonCatalog(
        [
            new DungeonSite(1, DungeonKind.Necropolis, "Fee", 1, 2, 10, 20, 30, 11, 21, 31, DungeonProtocol.AdenaItemId, 100)
        ]);
        var bench = World(clock, catalog);
        BenchPlayer member = await bench.EnterAsync("gate", "Payer", classId: 1);
        await AdvanceAsync(bench, clock);
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            member.Session, Join(SevenSignsCabal.Dusk, SevenSignsSeal.Avarice), CancellationToken.None));

        Assert.Equal(
            DungeonProtocol.Fee,
            await bench.World.TryDungeonAsync(member.Session, Enter(1), CancellationToken.None));
        Assert.NotEqual(10, member.Session.X);

        Assert.Null(await bench.World.TryGrantItemAsync(member.Session, DungeonProtocol.AdenaItemId, 100, CancellationToken.None));
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryDungeonAsync(member.Session, Enter(1), CancellationToken.None));
        Assert.Equal(10, member.Session.X);
        Assert.Equal(20, member.Session.Y);

        // The fee leaves the bag, so the client must see the row it lost. A fully spent stack reports 0 left.
        // The bag write commits on the persist worker, so the row is published when that batch drains.
        Console.WriteLine("[diag] about to drain");
        Assert.True(bench.World.DrainEconomyPersistForTests());
        Console.WriteLine("[diag] updates=" + bench.Rec.Of("FanoutInventoryUpdate").Count
            + " allCalls=" + string.Join(",", bench.Rec.Calls.Select(c => c.Method).Distinct())
            + " pending=" + bench.World.LedgerForTests.PendingFlushCount
            + " adena=" + member.Inventory?.CountOf(DungeonProtocol.AdenaItemId)
            + " storeAdena=" + member.Store.FindById(member.Session.Account, member.Session.ObjectId)?.Items?
                .Where(i => i.ItemId == DungeonProtocol.AdenaItemId).Sum(i => i.Count));
        var paid = Assert.IsType<InventoryUpdateMsg>(Assert.Single(bench.Rec.Of("FanoutInventoryUpdate"))[1]);
        var row = Assert.Single(paid.Changes);
        Assert.Equal(DungeonProtocol.AdenaItemId, row.ItemId);
        Assert.Equal(0, row.Count);
        Assert.Equal(2, row.Change);

        Assert.Equal(
            DungeonProtocol.Fee,
            await bench.World.TryDungeonAsync(member.Session, Enter(1), CancellationToken.None));
    }

    [Fact]
    public async Task Dead_members_and_unknown_dungeons_do_not_move()
    {
        var clock = new MutableGameClock(Start);
        var bench = World(clock, DungeonCatalog.LoadDefault());
        BenchPlayer member = await bench.EnterAsync("gate", "Dead", classId: 1);
        await AdvanceAsync(bench, clock);
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            member.Session, Join(SevenSignsCabal.Dawn, SevenSignsSeal.Avarice), CancellationToken.None));
        Assert.True(bench.World.TrySetPlayerDead(member.ObjectId, true));
        int x = member.Session.X;
        Assert.Equal(
            InventoryProtocol.Dead,
            await bench.World.TryDungeonAsync(member.Session, Enter(1), CancellationToken.None));
        Assert.Equal(x, member.Session.X);
        Assert.True(bench.World.TrySetPlayerDead(member.ObjectId, false));
        Assert.Equal(
            DungeonProtocol.Unknown,
            await bench.World.TryDungeonAsync(member.Session, Enter(99), CancellationToken.None));
        Assert.Equal("bad_request", await bench.World.TryDungeonAsync(member.Session, new DungeonEnterRequestMsg
        {
            DungeonId = 1,
            Action = 0
        }, CancellationToken.None));
        Assert.Empty(bench.Rec.Of("FanoutDungeonEntered"));
    }

    [Fact]
    public async Task Html_necro_on_entrance_npc_enters_via_shared_dungeon_path()
    {
        var clock = new MutableGameClock(Start);
        DungeonCatalog catalog = DungeonCatalog.LoadDefault();
        Assert.True(catalog.TryGet(1, out var sacrifice));
        Assert.True(catalog.TryGetByEntranceNpc(sacrifice.EntranceNpcId, out _));
        var bench = World(clock, catalog);
        BenchPlayer member = await bench.EnterAsync("gate", "Necro", classId: 1);
        await AdvanceAsync(bench, clock);
        Assert.Null(await bench.World.TrySevenSignsActionAsync(
            member.Session, Join(SevenSignsCabal.Dusk, SevenSignsSeal.Avarice), CancellationToken.None));

        var reply = new DungeonGateBypassHandler().Handle(new BypassCall
        {
            NpcObjectId = 1,
            NpcId = sacrifice.EntranceNpcId,
            NpcName = "Gate",
            NpcType = "teleporter",
            PlayerName = member.Player.Name,
            Command = "necro 262"
        });
        Assert.Equal(NpcServiceIntent.DungeonEnter, reply.Service);
        Assert.Equal("necro", reply.ServiceArg);

        Assert.Null(bench.World.NpcServiceForTest(
            member.Session, sacrifice.EntranceNpcId, NpcServiceIntent.DungeonEnter, serviceArg: "necro"));
        Assert.Equal(1, bench.World.PlayerDungeonId(member.ObjectId));
        Assert.Equal(sacrifice.EntranceX, member.Session.X);
    }

    [Fact]
    public void Request_and_result_codecs_round_trip()
    {
        var request = NetCodec.DecodeDungeonEnterRequest(NetCodec.EncodeDungeonEnterRequest(
            new DungeonEnterRequestNetMsg { DungeonId = 9, Action = DungeonProtocol.ActionEnter }));
        Assert.Equal(9, request.DungeonId);
        Assert.Equal(DungeonProtocol.ActionEnter, request.Action);

        var entered = NetCodec.DecodeDungeonEntered(NetCodec.EncodeDungeonEntered(new DungeonEnteredNetMsg
        {
            DungeonId = 9,
            X = -53174,
            Y = -250275,
            Z = -7911,
            Inside = true,
            Action = DungeonProtocol.ActionEnter
        }));
        Assert.Equal(9, entered.DungeonId);
        Assert.Equal(-53174, entered.X);
        Assert.Equal(-250275, entered.Y);
        Assert.Equal(-7911, entered.Z);
        Assert.True(entered.Inside);
        Assert.Equal(DungeonProtocol.ActionEnter, entered.Action);
    }

    static WorldBench World(MutableGameClock clock, DungeonCatalog catalog) => new(
        LoadTestCombatSettings.Disabled,
        clock: () => clock.UtcNow,
        sevenSigns: new SevenSignsEngine(clock.UtcNow),
        dungeons: catalog,
        dungeonAccess: new DungeonAccessOptions());

    static async Task AdvanceAsync(WorldBench bench, MutableGameClock clock)
    {
        clock.UtcNow = bench.World.SevenSigns.NextChange;
        Assert.True(await bench.World.AdvanceSevenSignsAsync(CancellationToken.None));
    }

    static DungeonEnterRequestMsg Enter(int dungeonId) => new()
    {
        DungeonId = dungeonId,
        Action = DungeonProtocol.ActionEnter
    };

    static SevenSignsActionRequestMsg Join(SevenSignsCabal cabal, SevenSignsSeal seal) => new()
    {
        Action = SevenSignsProtocol.ActionJoin,
        Cabal = (int)cabal,
        Seal = (int)seal
    };

    static DungeonEnteredMsg LastDungeon(WorldBench bench) =>
        Assert.IsType<DungeonEnteredMsg>(bench.Rec.Of("FanoutDungeonEntered").Last()[1]);

    static SystemMessageMsg LastSystemMessage(WorldBench bench) =>
        Assert.IsType<SystemMessageMsg>(bench.Rec.Of("FanoutSystemMessage").Last()[1]);
}
