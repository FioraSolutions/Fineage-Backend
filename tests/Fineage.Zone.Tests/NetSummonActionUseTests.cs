using Fineage.Accounts;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Siege;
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
    const int MechanicGolem = 25;
    const int HammerCrush = 4068;
    const int Gludio = 1;
    const int Gremlin = 20001;
    const int WolfCollar = 2375;
    const int SinEaterCollar = 4425;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open(Random? combatRandom = null, bool mobiusSiege = false)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            siege: mobiusSiege ? SiegeSettings.Mobius : null,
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

    static Task<string?> UseActionAsync(WorldBench bench, BenchPlayer owner, int actionId, bool ctrl = false, bool shift = false) =>
        bench.World.TrySummonActionUseAsync(owner.Session, actionId, ctrl, shift, Ct);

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

    static async Task RunUntilSummonSkillResolvedAsync(WorldBench bench, MutableClock clock, ZoneEntity summon, int maxSteps = 250)
    {
        long Now() => clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < maxSteps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            if (summon.Summon!.PendingSkillId == 0 && summon.CastingUntilMs <= Now() && summon.PendingHit == null)
                return;
        }

        Assert.Fail(
            $"summon skill did not resolve: pending={summon.Summon!.PendingSkillId} castingUntil={summon.CastingUntilMs} now={Now()}");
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
        Assert.True(kat.Summon.StartFollow);
        await RunAsync(bench, clock, 300);
        Assert.True(mob.CurHp <= 0);
        Assert.Equal(0, kat.Summon.TargetId);
        Assert.True(kat.Summon.Following);
        Assert.True(kat.Summon.StartFollow);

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
        owner.Player.CombatUntilUnixMs = clock.Now.ToUnixTimeMilliseconds() + 10_000;
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
        Assert.Equal(ZoneWorld.SysMsgServitorInBattle, Lines(bench).Last().Id);

        owner.Player.CombatUntilUnixMs = 0;
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
    }

    [Fact]
    public async Task Dead_servitor_unsummon_is_allowed()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "DeadDismiss");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        kat.CurHp = 0;
        kat.Dead = true;
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
    }

    [Fact]
    public async Task Pet_twenty_levels_above_owner_refuses_orders_with_1918()
    {
        var (bench, _) = Open();
        var owner = await PetOwnerAsync(bench, "HighPet");
        var wolf = await SummonPetAsync(bench, owner);
        wolf.Level = owner.Player.Level + 21;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 60, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        bench.Rec.Calls.Clear();
        Assert.Null(await UseActionAsync(bench, owner, 16));
        Assert.Equal(0, wolf.Summon!.TargetId);
        Assert.Equal(ZoneWorld.SysMsgPetTooHighLevel, Lines(bench).Last().Id);
    }

    [Fact]
    public async Task Immobilized_servitor_unsummon_sends_1865()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Rooted");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var template = Fineage.Game.GameData.LoadDefault().Skills.Require(1299);
        Assert.True(template.TryLevelData(1, out var levelData));
        Assert.True(bench.World.ApplyAbnormalFromSkill(template, levelData, kat, attacker: owner.Player));
        bench.Rec.Calls.Clear();
        Assert.Null(await UseActionAsync(bench, owner, 52));
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));
        Assert.Equal(ZoneWorld.SysMsgSummonImmobilized, Lines(bench).Last().Id);
    }

    [Fact]
    public async Task Silhouette_steal_blood_queues_and_damages_the_target()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Shade");
        var silhouette = bench.World.SpawnServitor(owner.Player, 1228, 2)!;
        Assert.Equal(14528, silhouette.NpcId);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        mob.MaxHp = mob.CurHp = 50_000;
        SelectTarget(owner, mob.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 47));
        Assert.Equal(4260, silhouette.Summon!.PendingSkillId);
        Assert.Equal(2, silhouette.Summon.PendingSkillLevel);
        int hp = mob.CurHp;
        await RunAsync(bench, clock, 40);
        Assert.True(mob.CurHp < hp);
    }

    [Fact]
    public async Task Wind_hatchling_wild_defense_buffs_the_pet_not_the_owner()
    {
        var (bench, clock) = Open();
        var owner = await PetOwnerAsync(bench, "Hatch", 3500);
        var hatchling = await SummonPetAsync(bench, owner, 3500);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        mob.MaxHp = mob.CurHp = 500_000;
        SelectTarget(owner, mob.ObjectId);
        await UseActionAsync(bench, owner, 16);
        Assert.Equal(mob.ObjectId, hatchling.Summon!.TargetId);

        Assert.Null(await UseActionAsync(bench, owner, 1004));
        Assert.Equal(4711, hatchling.Summon.PendingSkillId);
        Assert.Equal(hatchling.ObjectId, hatchling.Summon.PendingSkillTargetId);
        Assert.Equal(mob.ObjectId, hatchling.Summon.TargetId);
        await RunAsync(bench, clock, 20);
        Assert.Contains(hatchling.Abnormals, a => a.Id == 4711);
        Assert.DoesNotContain(owner.Player.Abnormals, a => a.Id == 4711);
        Assert.Equal(mob.ObjectId, hatchling.Summon.TargetId);
    }

    [Fact]
    public async Task Siege_servitor_special_action_refused_without_active_siege()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Cannon");
        var hog = bench.World.SpawnServitor(owner.Player, SummonWildHogCannonSkillId, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 32));
        Assert.Equal(0, hog.Summon!.PendingSkillId);
        Assert.Equal(SiegeProtocol.InvalidTarget, Lines(bench).Last().Id);
    }

    [Fact]
    public async Task Summon_debuff_special_skill_respects_peace_zone_without_ctrl()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (owner, player) = await kit.EnterAsync(classId: 0);
        var (_, victim) = await kit.EnterAsync(classId: 0);
        victim.PvpFlagged = true;
        var shade = kit.World.SpawnServitor(player, 1333, 9)!;
        Assert.Equal(14627, shade.NpcId);
        owner.SelectedTargetId = victim.ObjectId;
        Assert.Null(await kit.World.TrySummonActionUseAsync(owner, 1014, false, false, CancellationToken.None));
        Assert.Equal(0, shade.Summon!.PendingSkillId);
    }

    [Fact]
    public async Task Shift_pressed_refuses_approach_when_out_of_cast_range()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Shift");
        var shade = bench.World.SpawnServitor(owner.Player, 1228, 2)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 800, Y, Z);
        shade.X = X;
        shade.Y = Y;
        SelectTarget(owner, mob.ObjectId);
        bench.Rec.Calls.Clear();
        Assert.Null(await UseActionAsync(bench, owner, 47, shift: true));
        Assert.Equal(4260, shade.Summon!.PendingSkillId);
        await RunAsync(bench, clock, 3);
        Assert.Equal(0, shade.Summon.PendingSkillId);
        Assert.Equal(ZoneWorld.SysMsgTargetOutOfRange, Lines(bench).Last().Id);
    }

    const int SummonWildHogCannonSkillId = 299;
    const int SummonUnicornSeraphimSkillId = 1332;

    [Fact]
    public async Task Area_debuff_special_skill_targets_selected_mob()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Area");
        var soulless = bench.World.SpawnServitor(owner.Player, 1278, 1)!;
        Assert.Equal(14575, soulless.NpcId);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 36));
        Assert.Equal(4259, soulless.Summon!.PendingSkillId);
        Assert.Equal(mob.ObjectId, soulless.Summon.PendingSkillTargetId);
        Assert.Equal(0, soulless.Summon.TargetId);
    }

    [Fact]
    public async Task Party_buff_special_skill_targets_party_not_attack_target()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Party");
        var seraph = bench.World.SpawnServitor(owner.Player, SummonUnicornSeraphimSkillId, 6)!;
        seraph.CurMp = seraph.MaxMp;
        Assert.Equal(14440, seraph.NpcId);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        mob.MaxHp = mob.CurHp = 500_000;
        SelectTarget(owner, mob.ObjectId);
        await UseActionAsync(bench, owner, 22);
        Assert.Equal(mob.ObjectId, seraph.Summon!.TargetId);

        Assert.Null(await UseActionAsync(bench, owner, 1007));
        Assert.Equal(4702, seraph.Summon.PendingSkillId);
        Assert.Equal(seraph.ObjectId, seraph.Summon.PendingSkillTargetId);
        Assert.Equal(mob.ObjectId, seraph.Summon.TargetId);
        await RunAsync(bench, clock, 80);
        Assert.Equal(0, seraph.Summon.PendingSkillId);
        Assert.True(seraph.SkillReuseUntilMs.ContainsKey(4702), "party buff skill should have cast");
        Assert.Equal(mob.ObjectId, seraph.Summon.TargetId);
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

        owner.Player.CombatUntilUnixMs = clock.Now.ToUnixTimeMilliseconds() + 10_000;
        Assert.Null(await UseActionAsync(bench, owner, 19));
        Assert.Equal(ZoneWorld.SysMsgPetInBattle, Lines(bench).Last().Id);

        owner.Player.CombatUntilUnixMs = 0;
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
        Assert.True(kat.Summon.StartFollow);

        await UseActionAsync(bench, owner, 21);
        Assert.False(kat.Summon.StartFollow);
        Assert.Equal(mob.ObjectId, kat.Summon.TargetId);

        mob.CurHp = 0;
        mob.Dead = true;
        await RunAsync(bench, clock, 5);
        Assert.Equal(0, kat.Summon.TargetId);
        Assert.False(kat.Summon.Following);
        Assert.False(kat.Summon.StartFollow);
    }

    [Fact]
    public async Task Attack_then_kill_restores_follow_when_start_follow_was_true()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Resume");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 90, Y, Z);
        owner.MoveTo(X + 50, Y, Z);
        SelectTarget(owner, mob.ObjectId);
        await UseActionAsync(bench, owner, 22);
        Assert.True(kat.Summon!.StartFollow);
        await RunAsync(bench, clock, 300);
        Assert.True(mob.CurHp <= 0);
        Assert.Equal(0, kat.Summon.TargetId);
        owner.MoveTo(X + 500, Y, Z);
        await RunAsync(bench, clock, 60);
        Assert.True(ZoneCombat_Within(kat, owner.Player, ZoneWorld.SummonFollowRange + 80));
    }

    [Fact]
    public async Task Passive_summon_attack_refused_and_doors_need_active_siege_like_players()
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
        int doorHp = door.CurHp;
        SelectTarget(owner, door.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 22));
        Assert.Equal(0, kat.Summon!.TargetId);
        Assert.Equal(doorHp, door.CurHp);

        await bench.World.LeaveAsync(owner.Session, Ct);
        var (siegeBench, siegeClock) = Open(mobiusSiege: true);
        siegeBench.World.LoadCastleDoorsFromTable(new DoorTable([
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
                ClanHallId = 34
            }
        ]));
        var hall = siegeBench.World.ChSieges.Find(34)!;
        hall.InProgress = true;
        hall.OwnerClanId = 99_001;
        var attacker = await SiegeLeaderAsync(siegeBench, "siegeatk", "DoorSmash");
        var gate = siegeBench.World.FindCastleDoorEntity(hallDoorId)!;
        int gateHp = gate.CurHp;
        var golem = siegeBench.World.SpawnServitor(attacker.Player, SummonSiegeGolem, 1)!;
        golem.X = gate.X;
        golem.Y = gate.Y;
        golem.Z = gate.Z;
        attacker.Player.X = attacker.Session.X = gate.X;
        attacker.Player.Y = attacker.Session.Y = gate.Y;
        attacker.Player.Z = attacker.Session.Z = gate.Z;
        SelectTarget(attacker, gate.ObjectId);
        Assert.Null(await UseActionAsync(siegeBench, attacker, 22));
        Assert.Equal(gate.ObjectId, golem.Summon!.TargetId);
        await RunAsync(siegeBench, siegeClock, 40);
        Assert.True(gate.CurHp < gateHp);
    }

    [Fact]
    public async Task Siege_npc_skill_accepted_during_siege_and_door_skill_refused_without_siege()
    {
        const int hallDoorId = 17220001;
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "SkillDoor");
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
        var golem = bench.World.SpawnServitor(owner.Player, MechanicGolem, 1)!;
        golem.X = door.X;
        golem.Y = door.Y;
        golem.Z = door.Z;
        owner.Player.X = owner.Session.X = door.X;
        owner.Player.Y = owner.Session.Y = door.Y;
        owner.Player.Z = owner.Session.Z = door.Z;
        int doorHp = door.CurHp;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseSkill, SkillId = HammerCrush, TargetObjectId = door.ObjectId },
            Ct));
        Assert.Equal(0, golem.Summon!.PendingSkillId);
        Assert.Equal(ZoneWorld.SysMsgSummonWrongTarget, Lines(bench).Last().Id);
        Assert.Equal(doorHp, door.CurHp);

        await bench.World.LeaveAsync(owner.Session, Ct);
        var (siegeBench, siegeClock) = Open(mobiusSiege: true);
        var leader = await SiegeLeaderAsync(siegeBench, "twratk", "TowerRaid");
        Assert.Null(await siegeBench.World.TrySiegeRegisterAsync(leader.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
        siegeClock.Now = DateTimeOffset.FromUnixTimeMilliseconds(siegeBench.World.Sieges.Find(Gludio)!.SiegeUnixMs);
        Assert.Equal(SiegeStartKind.Started, siegeBench.World.StartSiege(Gludio));
        var tower = siegeBench.World.SiegeNpcsForCastle(Gludio)
            .First(n => n.SiegeNpc!.Role == SiegeNpcRole.ControlTower);
        var mechanic = siegeBench.World.SpawnServitor(leader.Player, MechanicGolem, 1)!;
        mechanic.X = tower.X;
        mechanic.Y = tower.Y;
        mechanic.Z = tower.Z;
        leader.Player.X = leader.Session.X = tower.X;
        leader.Player.Y = leader.Session.Y = tower.Y;
        leader.Player.Z = leader.Session.Z = tower.Z;
        Assert.Null(await siegeBench.World.TrySummonCommandAsync(leader.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseSkill, SkillId = HammerCrush, TargetObjectId = tower.ObjectId },
            Ct));
        Assert.Equal(HammerCrush, mechanic.Summon!.PendingSkillId);
        Assert.Equal(tower.ObjectId, mechanic.Summon.TargetId);
        await RunAsync(siegeBench, siegeClock, 60);
        Assert.True(tower.CurHp < tower.MaxHp);
    }

    [Fact]
    public async Task Summon_stops_attacking_door_when_siege_ends()
    {
        const int hallDoorId = 17220001;
        var (siegeBench, siegeClock) = Open(mobiusSiege: true);
        siegeBench.World.LoadCastleDoorsFromTable(new DoorTable([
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
                ClanHallId = 34
            }
        ]));
        var hall = siegeBench.World.ChSieges.Find(34)!;
        hall.InProgress = true;
        hall.OwnerClanId = 99_001;
        var attacker = await SiegeLeaderAsync(siegeBench, "endsiege", "EndSmash");
        var gate = siegeBench.World.FindCastleDoorEntity(hallDoorId)!;
        var golem = siegeBench.World.SpawnServitor(attacker.Player, SummonSiegeGolem, 1)!;
        golem.X = gate.X;
        golem.Y = gate.Y;
        golem.Z = gate.Z;
        attacker.Player.X = attacker.Session.X = gate.X;
        attacker.Player.Y = attacker.Session.Y = gate.Y;
        attacker.Player.Z = attacker.Session.Z = gate.Z;
        SelectTarget(attacker, gate.ObjectId);
        Assert.Null(await UseActionAsync(siegeBench, attacker, 22));
        Assert.Equal(gate.ObjectId, golem.Summon!.TargetId);
        await RunAsync(siegeBench, siegeClock, 15);
        int hpAfter = gate.CurHp;
        Assert.True(hpAfter < gate.MaxHp);

        hall.InProgress = false;
        await RunAsync(siegeBench, siegeClock, 5);
        Assert.Equal(0, golem.Summon.TargetId);
        int hpLater = gate.CurHp;
        await RunAsync(siegeBench, siegeClock, 30);
        Assert.Equal(hpLater, gate.CurHp);
    }

    static async Task<BenchPlayer> SiegeLeaderAsync(WorldBench bench, string account, string clanName)
    {
        var leader = await bench.EnterAsync(account, account + "L", level: 40, x: X, y: Y, z: Z, clearRecorder: false);
        int characterId = leader.Ticket.CharacterId;
        var clan = bench.Store.InsertClan(
            new ClanRecord(0, clanName, 4, characterId, 0, 0, 0,
                [new ClanMemberRecord(characterId, account, account + "L", HumanClasses.Fighter, 40, 0)]),
            new CharacterClanState(account, characterId, 0, 0, 0));
        Assert.NotNull(clan);
        Assert.True(bench.World.ReloadClansFromStore());
        leader.ClanId = clan!.Id;
        leader.Player.ClanId = clan.Id;
        return leader;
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

    [Fact]
    public async Task Wild_stun_special_damages_and_applies_stun_abnormal()
    {
        var (bench, clock) = Open(combatRandom: new AlwaysLandCombatRandom());
        const int hatchCollar = 3500;
        var owner = await PetOwnerAsync(bench, "WildStun", hatchCollar);
        var hatch = await SummonPetAsync(bench, owner, hatchCollar);
        hatch.CurMp = hatch.MaxMp;
        hatch.Summon!.Pet!.Fed = 999;
        var prey = bench.World.SpawnMonsterAt(Gremlin, X + 35, Y, Z);
        prey.MaxHp = prey.CurHp = 50_000;
        SelectTarget(owner, prey.ObjectId);
        int preyHp = prey.CurHp;
        Assert.Null(await UseActionAsync(bench, owner, 1003));
        Assert.Equal(4710, hatch.Summon!.PendingSkillId);
        hatch.Summon.Pet!.Fed = 999;
        await RunUntilSummonSkillResolvedAsync(bench, clock, hatch);
        Assert.True(prey.CurHp < preyHp, "Wild Stun should damage the target");
        Assert.Contains(prey.Abnormals, a => a.Id == 4710);
    }

    [Fact]
    public async Task Debuff_special_on_player_sets_owner_pvp_flag()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "PvpFlag");
        var victim = await bench.EnterAsync("pvpvic", "PvpVic", level: 40, x: X + 35, y: Y, z: Z, clearRecorder: false);
        victim.Player.PvpFlagged = true;
        var shade = bench.World.SpawnServitor(owner.Player, 1333, 9)!;
        shade.CurMp = shade.MaxMp;
        shade.X = victim.Player.X + 15;
        shade.Y = victim.Player.Y;
        shade.Z = victim.Player.Z;
        owner.Player.PvpFlagged = false;
        SelectTarget(owner, victim.Player.ObjectId);
        Assert.Null(await UseActionAsync(bench, owner, 1014, ctrl: true));
        Assert.Equal(4706, shade.Summon!.PendingSkillId);
        await RunUntilSummonSkillResolvedAsync(bench, clock, shade);
        Assert.Contains(victim.Player.Abnormals, a => a.Id == 4706);
        Assert.True(owner.Player.PvpFlagged, "landing a debuff on a player should flag the owner");
    }

    [Fact]
    public async Task Hall_door_special_skill_actions_queue_during_clan_hall_siege()
    {
        const int hallDoorId = 17220001;
        var (siegeBench, _) = Open(mobiusSiege: true);
        siegeBench.World.LoadCastleDoorsFromTable(new DoorTable([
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
                ClanHallId = 34
            }
        ]));
        var hall = siegeBench.World.ChSieges.Find(34)!;
        hall.InProgress = true;
        hall.OwnerClanId = 99_001;
        var attacker = await SiegeLeaderAsync(siegeBench, "skill41", "DoorSkill");
        var gate = siegeBench.World.FindCastleDoorEntity(hallDoorId)!;
        var hog = siegeBench.World.SpawnServitor(attacker.Player, SummonWildHogCannonSkillId, 1)!;
        hog.CurMp = hog.MaxMp;
        hog.X = gate.X;
        hog.Y = gate.Y;
        hog.Z = gate.Z;
        attacker.Player.X = attacker.Session.X = gate.X;
        attacker.Player.Y = attacker.Session.Y = gate.Y;
        attacker.Player.Z = attacker.Session.Z = gate.Z;
        SelectTarget(attacker, gate.ObjectId);
        Assert.Null(await UseActionAsync(siegeBench, attacker, 41));
        Assert.Equal(4230, hog.Summon!.PendingSkillId);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(1000)]
    public void Special_summon_skill_action_ids_are_routed(int actionId)
    {
        Assert.True(SummonActionTable.TryGet(actionId, out var entry));
        Assert.Equal(SummonActionKind.SpecialSkill, entry.Kind);
    }

    [Fact]
    public async Task Toggle_follow_during_pickup_clears_pickup_and_applies_immediately()
    {
        var (bench, _) = Open();
        var owner = await PetOwnerAsync(bench, "Pick");
        var wolf = await SummonPetAsync(bench, owner);
        int ground = bench.World.PlaceGround(owner.Player, 57, 5);
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.PickUp, TargetObjectId = ground }, Ct));
        Assert.Equal(ground, wolf.Summon!.Pet!.PickupTargetId);

        await UseActionAsync(bench, owner, 15);
        Assert.Equal(0, wolf.Summon.Pet.PickupTargetId);
        Assert.False(wolf.Summon.Following);
        Assert.False(wolf.Summon.StartFollow);
    }

    [Fact]
    public async Task Packet_handler_summon_follow_and_special_skill_are_accepted()
    {
        var (bench, _) = Open();
        var owner = await SummonerAsync(bench, "Handler");
        bench.World.SpawnServitor(owner.Player, SummonKat, 1);
        string? rejectCode = null;
        var handler = new ShortcutActionPacketHandler(bench.World,
            (_, code, _, _) => { rejectCode = code; return Task.CompletedTask; });

        var follow = new PacketEnvelope
        {
            Opcode = NetOpcode.RequestActionUse,
            Payload = NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 21 })
        };
        var followTask = handler.OnActionUseAsync(null!, owner.Session, follow, Ct);
        bench.World.RunSimulationStep();
        await followTask;
        Assert.Null(rejectCode);

        var skill = new PacketEnvelope
        {
            Opcode = NetOpcode.RequestActionUse,
            Payload = NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 47 })
        };
        var skillTask = handler.OnActionUseAsync(null!, owner.Session, skill, Ct);
        bench.World.RunSimulationStep();
        await skillTask;
        Assert.Null(rejectCode);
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

/// <summary>Every combat roll succeeds so activate-rate debuffs (Wild Stun) always land in tests.</summary>
sealed class AlwaysLandCombatRandom : Random
{
    public override int Next(int maxValue) => 0;
    public override int Next(int minValue, int maxValue) => minValue;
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