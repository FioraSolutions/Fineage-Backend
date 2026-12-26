using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Mobius <c>RequestActionUse</c> basic pet / servitor orders (PR A, #1473).</summary>
[Trait("Category", "Integration")]
public sealed class NetSummonActionUseTests
{
    const int SummonKat = 1111;
    const int SummonSiegeGolem = 13;
    const int Gremlin = 20001;
    const int WolfCollar = 2375;
    const int SinEaterCollar = 4425;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open(Random? combatRandom = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            combatRandom: combatRandom ?? new Random(42)), clock);
    }

    static List<SystemMessageMsg> Lines(WorldBench bench) =>
        bench.Rec.Of("FanoutSystemMessage").Select(args => (SystemMessageMsg)args[1]!).ToList();

    static Task<BenchPlayer> SummonerAsync(WorldBench bench, string name) =>
        bench.EnterAsync(name.ToLowerInvariant(), name, [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);

    static async Task<BenchPlayer> PetOwnerAsync(WorldBench bench, string name, int collarItemId = WolfCollar)
    {
        var owner = await bench.EnterAsync(name.ToLowerInvariant(), name,
            [new StoredItem(57, 1000, -1), new StoredItem(collarItemId, 1, -1)], level: 20, x: X, y: Y, z: Z);
        return owner;
    }

    static int CollarOf(BenchPlayer owner, int itemId) =>
        owner.Inventory.Items.Single(i => i.ItemId == itemId).ObjectId;

    static async Task<ZoneEntity> SummonPetAsync(WorldBench bench, BenchPlayer owner, int collarItemId = WolfCollar)
    {
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, CollarOf(owner, collarItemId), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        return bench.World.SummonOfOnStep(owner.Player)!;
    }

    static Task<string?> UseActionAsync(WorldBench bench, BenchPlayer owner, int actionId, bool ctrl = false) =>
        bench.World.TrySummonActionUseAsync(owner.Session, actionId, ctrl, false, Ct);

    static void SelectTarget(BenchPlayer owner, int targetId) =>
        owner.Session.SelectedTargetId = targetId;

    static async Task RunAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    static bool ZoneCombat_Within(ZoneEntity a, ZoneEntity b, int range) =>
        (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y) <= (long)range * range;

    [Fact]
    public async Task Servitor_follow_stay_follow_stop_and_attack()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Serv");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        Assert.True(kat.Summon!.Following);
        Assert.True(kat.Summon.StartFollow);

        await UseActionAsync(bench, owner, 21);
        Assert.False(kat.Summon.Following);
        Assert.False(kat.Summon.StartFollow);

        await UseActionAsync(bench, owner, 21);
        Assert.True(kat.Summon.Following);
        Assert.True(kat.Summon.StartFollow);

        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        await UseActionAsync(bench, owner, 22);
        Assert.Equal(mob.ObjectId, kat.Summon.TargetId);
        await RunAsync(bench, clock, 300);
        Assert.True(mob.CurHp <= 0);

        mob = bench.World.SpawnMonsterAt(Gremlin, X + 130, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        kat.Summon.StartFollow = true;
        kat.Summon.Following = false;
        kat.Summon.TargetId = mob.ObjectId;
        await UseActionAsync(bench, owner, 23);
        Assert.Equal(0, kat.Summon.TargetId);
        Assert.True(kat.Summon.Following);
    }

    [Fact]
    public async Task Servitor_attack_white_player_without_ctrl_invalidates_target_and_clears_follow_intent()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Rogue");
        var victim = await bench.EnterAsync("mark", "Mark", level: 40, x: X + 80, y: Y, z: Z, clearRecorder: false);
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        SelectTarget(owner, victim.ObjectId);
        bench.Rec.Calls.Clear();

        Assert.Null(await UseActionAsync(bench, owner, 22));
        Assert.Equal(0, kat.Summon!.TargetId);
        Assert.Equal(SiegeProtocol.InvalidTarget, Lines(bench).Last().Id);
        Assert.False(kat.Summon.Following);
        Assert.False(kat.Summon.StartFollow);
    }

    [Fact]
    public async Task Servitor_move_then_one_follow_click_follows_immediately()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Move");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mark = bench.World.SpawnMonsterAt(Gremlin, X + 100, Y + 100, Z);
        SelectTarget(owner, mark.ObjectId);
        await UseActionAsync(bench, owner, 53);
        Assert.False(kat.Summon!.Following);
        Assert.False(kat.Summon.StartFollow);

        await UseActionAsync(bench, owner, 21);
        Assert.True(kat.Summon.Following);
        Assert.True(kat.Summon.StartFollow);

        owner.MoveTo(X + 400, Y, Z);
        await RunAsync(bench, clock, 80);
        Assert.True(ZoneCombat_Within(kat, owner.Player, ZoneWorld.SummonFollowRange + 50));
    }

    [Fact]
    public async Task Servitor_unsummon_and_combat_refusal()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Dismiss");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        kat.CombatUntilUnixMs = clock.Now.ToUnixTimeMilliseconds() + 10_000;
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
        Assert.Equal(ZoneWorld.SysMsgServitorInBattle, Lines(bench).Last().Id);

        kat.CombatUntilUnixMs = 0;
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
    }

    [Fact]
    public async Task Pet_orders_pickup_ignored_and_unsummon_guards()
    {
        var (bench, clock) = Open();
        var owner = await PetOwnerAsync(bench, "Pet");
        var wolf = await SummonPetAsync(bench, owner);
        int fed0 = wolf.Summon!.Pet!.Fed;

        Assert.Null(await UseActionAsync(bench, owner, 18));
        Assert.Equal(fed0, wolf.Summon.Pet.Fed);
        Assert.Equal(0, wolf.Summon.TargetId);

        await UseActionAsync(bench, owner, 15);
        await UseActionAsync(bench, owner, 15);
        Assert.True(wolf.Summon.Following);

        wolf.CombatUntilUnixMs = clock.Now.ToUnixTimeMilliseconds() + 10_000;
        Assert.Null(await UseActionAsync(bench, owner, 19));
        Assert.Equal(ZoneWorld.SysMsgPetInBattle, Lines(bench).Last().Id);

        wolf.CombatUntilUnixMs = 0;
        wolf.Summon.Pet.Fed = 10;
        Assert.Null(await UseActionAsync(bench, owner, 19));
        Assert.Equal(ZoneWorld.SysMsgHungryPetNoReturn, Lines(bench).Last().Id);

        wolf.Summon.Pet.Fed = 900;
        wolf.CurHp = 0;
        wolf.Dead = true;
        Assert.Null(await UseActionAsync(bench, owner, 19));
        Assert.Equal(ZoneWorld.SysMsgDeadPetCannotReturn, Lines(bench).Last().Id);
    }

    [Fact]
    public async Task Servitor_only_actions_ignore_pets_and_pet_or_servitor_actions_work_on_servitors()
    {
        var (bench, _) = Open();
        var owner = await PetOwnerAsync(bench, "Scope");
        var wolf = await SummonPetAsync(bench, owner);
        wolf.Summon!.Following = true;
        Assert.Null(await UseActionAsync(bench, owner, 21));
        Assert.True(wolf.Summon.Following);

        await bench.World.LeaveAsync(owner.Session, Ct);
        var owner2 = await SummonerAsync(bench, "Scope2");
        var kat = bench.World.SpawnServitor(owner2.Player, SummonKat, 1)!;
        await UseActionAsync(bench, owner2, 15);
        Assert.False(kat.Summon!.Following);
    }

    [Fact]
    public async Task Toggle_during_attack_flips_only_start_follow_until_target_dies()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Toggle");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        mob.MaxHp = mob.CurHp = 500_000;
        SelectTarget(owner, mob.ObjectId);
        await UseActionAsync(bench, owner, 22);
        Assert.Equal(mob.ObjectId, kat.Summon!.TargetId);
        Assert.False(kat.Summon.StartFollow);
        Assert.False(kat.Summon.Following);

        await UseActionAsync(bench, owner, 21);
        Assert.True(kat.Summon.StartFollow);
        Assert.False(kat.Summon.Following);
        Assert.Equal(mob.ObjectId, kat.Summon.TargetId);

        mob.CurHp = 0;
        mob.Dead = true;
        await RunAsync(bench, clock, 5);
        Assert.Equal(0, kat.Summon.TargetId);
        Assert.True(kat.Summon.Following);
        Assert.True(kat.Summon.StartFollow);
    }

    [Fact]
    public async Task Passive_summon_attack_refused_and_siege_servitor_only_may_target_doors()
    {
        var (bench, _) = Open();
        var sinOwner = await PetOwnerAsync(bench, "SinPassive", SinEaterCollar);
        var passive = await SummonPetAsync(bench, sinOwner, SinEaterCollar);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 60, Y, Z);
        SelectTarget(sinOwner, mob.ObjectId);
        Assert.Null(await UseActionAsync(bench, sinOwner, 16));
        Assert.Equal(0, passive.Summon!.TargetId);

        await bench.World.LeaveAsync(sinOwner.Session, Ct);
        var owner = await SummonerAsync(bench, "Gates");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;

        const int hallDoorId = 17220001;
        bench.World.LoadCastleDoorsFromTable(new DoorTable([
            new DoorInstance
            {
                Id = hallDoorId,
                Name = "test_gate",
                X = -84495,
                Y = 155208,
                Z = -3150,
                Nodes = [(-84494, 155208), (-84494, 155246), (-84497, 155246), (-84496, 155208)],
                MinZ = -3192,
                MaxZ = -2742,
                MinX = -84497,
                MaxX = -84494,
                MinY = 155208,
                MaxY = 155246,
                ClanHallId = 28
            }
        ]));
        var door = bench.World.FindCastleDoorEntity(hallDoorId)!;
        SelectTarget(owner, door.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 22));
        Assert.Equal(0, kat.Summon!.TargetId);

        await bench.World.LeaveAsync(owner.Session, Ct);
        var owner2 = await SummonerAsync(bench, "Siege");
        owner2.Player.X = owner2.Session.X = door.X;
        owner2.Player.Y = owner2.Session.Y = door.Y;
        owner2.Player.Z = owner2.Session.Z = door.Z;
        var golem = bench.World.SpawnServitor(owner2.Player, SummonSiegeGolem, 1)!;
        golem.X = door.X;
        golem.Y = door.Y;
        golem.Z = door.Z;
        SelectTarget(owner2, door.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner2, 22));
        Assert.Equal(door.ObjectId, golem.Summon!.TargetId);
    }

    [Fact]
    public async Task Peace_zone_attack_sends_cannot_attack_in_peace()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (owner, player) = await kit.EnterAsync(classId: 0);
        var (victimSession, victim) = await kit.EnterAsync(classId: 0);
        victim.PvpFlagged = true;
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        owner.SelectedTargetId = victim.ObjectId;
        Assert.True(kit.World.Peace.Contains(player.X, player.Y, player.Z));

        Assert.Null(await kit.World.TrySummonActionUseAsync(owner, 22, true, false, CancellationToken.None));
        Assert.Equal(0, kat.Summon!.TargetId);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            m => ((SystemMessageMsg)m[1]!).Id == ZoneWorld.SysMsgPeaceTarget);
    }

    [Fact]
    public async Task Sin_eater_chat_broadcasts_creature_say()
    {
        var (bench, _) = Open(new Random(0));
        var owner = await PetOwnerAsync(bench, "Sin", SinEaterCollar);
        var eater = await SummonPetAsync(bench, owner, SinEaterCollar);
        Assert.Equal(12564, eater.NpcId);
        var (bridge, rec) = NetBridgeRecorder.Create();
        bench.World.NetBridge = bridge;
        await bench.EnterAsync("watch", "Watch", x: X + 50, y: Y, z: Z, clearRecorder: false);

        Assert.Null(await UseActionAsync(bench, owner, 1001));
        var say = Assert.Single(rec.Says());
        Assert.Equal(ChatProtocol.All, say.ChatType);
        Assert.Contains(say.Text, ZoneWorldSummonsActionsRef.SinEaterLines);

        await bench.World.LeaveAsync(owner.Session, Ct);
        var wolfOwner = await PetOwnerAsync(bench, "Wolf");
        await SummonPetAsync(bench, wolfOwner);
        rec.Calls.Clear();
        Assert.Null(await UseActionAsync(bench, wolfOwner, 1001));
        Assert.Empty(rec.Says());
    }

    [Fact]
    public async Task No_summon_or_blocked_owner_is_a_no_op()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Alone");
        Assert.Null(await UseActionAsync(bench, owner, 21));

        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.Dead = true;
        Assert.Null(await UseActionAsync(bench, owner, 21));
        Assert.True(kat.Summon!.Following);

        owner.Player.Dead = false;
        owner.Player.FakeDeath = true;
        Assert.Null(await UseActionAsync(bench, owner, 21));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(1000)]
    public void Special_summon_skill_action_ids_are_not_pr_a_routes(int actionId)
    {
        Assert.False(SummonActionTable.TryGet(actionId, out _));
    }

    [Fact]
    public async Task Summon_command_attack_honors_passive_npc_gate()
    {
        var (bench, _) = Open();
        var owner = await PetOwnerAsync(bench, "Cmd", SinEaterCollar);
        var passive = await SummonPetAsync(bench, owner, SinEaterCollar);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Attack, TargetObjectId = mob.ObjectId }, Ct));
        Assert.Equal(0, passive.Summon!.TargetId);
    }
}

/// <summary>Test access to Sin Eater chat lines for assertion.</summary>
static file class ZoneWorldSummonsActionsRef
{
    public static readonly string[] SinEaterLines =
    [
        "Using a special skill here could trigger a bloodbath!",
        "Hey! What do you expect of me?",
        "Ugggggh! Push! Its not coming out.",
        "Ah, I missed the mark!",
    ];
}