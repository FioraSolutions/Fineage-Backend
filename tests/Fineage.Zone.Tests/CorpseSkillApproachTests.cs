using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class CorpseSkillApproachTests
{
    const int LifeScavenge = 46;
    const int CorpseLifeDrain = 1151;
    const int Sweeper = 42;
    const int Spoil = 254;
    const int Resurrection = 1016;
    const int SummonReanimated = 1129;
    const int Gremlin = 20001;
    const int CrystalC = 1459;
    const int MobId = 9_401_801;
    static readonly CancellationToken Ct = CancellationToken.None;

    static NetTestKit Kit()
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, Gremlin, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40)
        };
        return new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["corpse"] = new("corpse", true, npcs) }),
            "corpse",
            geo: GeoEngine.Empty);
    }

    static void KillMob(NetTestKit kit, ZoneEntity mob)
    {
        mob.CurHp = 0;
        mob.Dead = true;
        kit.World.SetDecayAtMs(mob, kit.Now.ToUnixTimeMilliseconds() + 60_000);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob)> NecroNearCorpseAsync(
        int skillId, int classId = 8, int level = 40)
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: classId, race: 0, level: level);
        player.KnownSkills[skillId] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.MaxHp = mob.CurHp = 50_000;
        KillMob(kit, mob);
        return (kit, session, player, mob);
    }

    [Theory]
    [InlineData(LifeScavenge)]
    [InlineData(CorpseLifeDrain)]
    public async Task Corpse_drain_scavenge_out_of_range_queues_approach_then_casts(int skillId)
    {
        var (kit, session, player, mob) = await NecroNearCorpseAsync(skillId);
        player.X = mob.X + 500;
        player.Y = mob.Y;
        int mpBefore = player.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, mob.ObjectId, Ct));
        Assert.Equal(skillId, player.Intent.PendingCastSkillId);
        Assert.Equal(mob.ObjectId, player.Intent.ApproachTargetId);
        Assert.True(player.Intent.PendingCastTargetWireGeneration > 0);
        Assert.Equal(mpBefore, player.CurMp);

        kit.Now = kit.Now.AddSeconds(4);
        await kit.World.RunPlayerCombatTickAsync(Ct);
        kit.World.ResolvePendingHitNow(player);

        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.False(kit.World.TryGetEntityById(MobId, out _), "ConsumeBody despawns the corpse");
        Assert.True(player.CurHp > 1);
        Assert.True(player.CurMp < mpBefore);
    }

    [Fact]
    public async Task Sweeper_out_of_range_queues_approach_then_loots()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 54, race: 4, level: 40);
        player.KnownSkills[Spoil] = 11;
        player.KnownSkills[Sweeper] = 1;
        player.CurMp = 500;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.Level = 1;
        mob.MaxHp = mob.CurHp = 500;
        player.X = mob.X + 10;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Spoil, mob.ObjectId, Ct));
        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(player.ObjectId, mob.SpoilerObjectId);
        KillMob(kit, mob);
        mob.SweepItems.Clear();
        mob.SweepItems.Add(new Fineage.Zone.Drops.DropStack(1864, 2));

        // castRange 20 → SkillCastReach ~37; +120 is out of range but a short walk (unlike +500 drain/scavenge cases).
        player.X = mob.X + 120;
        int mpBefore = player.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Sweeper, mob.ObjectId, Ct));
        Assert.Equal(Sweeper, player.Intent.PendingCastSkillId);
        Assert.Equal(mpBefore, player.CurMp);

        for (int i = 0; i < 15; i++)
        {
            kit.Now = kit.Now.AddSeconds(1);
            await kit.World.RunPlayerCombatTickAsync(Ct);
            if (player.Intent.PendingCastSkillId == 0 && player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds())
                break;
        }
        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(2, player.Inventory!.CountOf(1864));
    }

    [Fact]
    public async Task Sweeper_on_living_mob_refused_without_approach()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 54, race: 4);
        player.KnownSkills[Sweeper] = 1;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.MaxHp = mob.CurHp = 500;
        player.X = mob.X + 80;

        var err = await kit.World.TrySkillUseAsync(session, Sweeper, mob.ObjectId, Ct);
        Assert.True(err is null or SkillProtocol.UnsuitableTerms or SkillProtocol.Target);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.Equal(0, player.Intent.ApproachTargetId);
    }

    [Fact]
    public async Task Corpse_drain_mid_approach_decay_aborts_without_spending_mp()
    {
        var (kit, session, player, mob) = await NecroNearCorpseAsync(CorpseLifeDrain);
        player.X = mob.X + 500;
        int mpBefore = player.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, CorpseLifeDrain, mob.ObjectId, Ct));
        long eta = player.Intent.PendingCastAtUnixMs - kit.Now.ToUnixTimeMilliseconds();
        kit.World.SetDecayAtMs(mob, kit.Now.ToUnixTimeMilliseconds() + Math.Max(500, eta / 2));
        kit.Now = kit.Now.AddMilliseconds(eta + 2000);
        kit.World.TickCorpseDecayNow();
        await kit.World.RunPlayerCombatTickAsync(Ct);
        Assert.Equal(mpBefore, player.CurMp);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
    }

    [Fact]
    public async Task Auto_attack_aborts_approach_when_target_dies_mid_run()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 3, level: 40);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.MaxHp = mob.CurHp = 500;
        player.X = mob.X + 200;
        session.SelectedTargetId = mob.ObjectId;

        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, Ct));
        Assert.Equal(mob.ObjectId, player.Intent.AutoAttackTargetId);
        Assert.Equal(mob.ObjectId, player.Intent.ApproachTargetId);

        KillMob(kit, mob);
        await kit.World.RunPlayerCombatTickAsync(Ct);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Equal(0, player.Intent.ApproachTargetId);
    }

    [Fact]
    public async Task Player_move_cancels_pending_corpse_cast_approach()
    {
        var (kit, session, player, mob) = await NecroNearCorpseAsync(LifeScavenge);
        player.X = mob.X + 500;
        Assert.Null(await kit.World.TrySkillUseAsync(session, LifeScavenge, mob.ObjectId, Ct));
        Assert.Equal(LifeScavenge, player.Intent.PendingCastSkillId);

        Assert.Null(await kit.World.TryMoveAsync(session, player.X - 10, player.Y, player.Z, Ct));
        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.Equal(0, player.Intent.ApproachTargetId);
    }

    [Fact]
    public void Corpse_cast_reach_uses_collision_slack_not_flat_cast_plus_100()
    {
        int reach = ZoneCombat.SkillCastReach(400, ZoneCombat.PlayerCollisionRadius, 8);
        Assert.Equal(417, reach);
        Assert.False(ZoneCombat.Within(0, 0, 450, 0, reach));
        Assert.True(ZoneCombat.Within(0, 0, 417, 0, reach));
    }

    [Fact]
    public async Task Resurrection_out_of_range_queues_approach()
    {
        var kit = Kit();
        var mob = kit.World.FirstAttackableNpc()!;
        var (reviverSession, reviver) = await kit.EnterAsync(classId: 10, level: 40, x: mob.X, y: mob.Y, z: mob.Z);
        var (deadSession, dead) = await kit.EnterAsync(classId: 0, x: mob.X + 20, y: mob.Y, z: mob.Z);
        reviver.KnownSkills[Resurrection] = 1;
        reviver.CurMp = reviver.MaxMp = 2000;
        kit.World.KillPlayerByNpcOnStep(dead, mob);

        reviver.X = dead.X + 500;
        reviverSession.SelectedTargetId = dead.ObjectId;
        int mpBefore = reviver.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(reviverSession, Resurrection, dead.ObjectId, Ct));
        Assert.Equal(Resurrection, reviver.Intent.PendingCastSkillId);
        Assert.Equal(dead.ObjectId, reviver.Intent.ApproachTargetId);
        Assert.Equal(mpBefore, reviver.CurMp);
    }

    [Fact]
    public async Task Corpse_summon_out_of_range_queues_approach()
    {
        const int x = 46045, y = 41251, z = -3440;
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var all = new List<StoredItem> { new(57, 1000, -1), new(CrystalC, 10, -1) };
        var owner = await bench.EnterAsync("farnecro", "FarNecro", [.. all], level: 40, x: x, y: y, z: z);
        owner.Player.KnownSkills[SummonReanimated] = 1;
        owner.Player.CurMp = owner.Player.MaxMp = 2000;

        var mob = bench.World.SpawnMonsterAt(Gremlin, x + 120, y, z);
        mob.CurHp = 0;
        bench.World.SetDecayAtMs(mob, bench.Now().ToUnixTimeMilliseconds() + 60_000);
        int mpBefore = owner.Player.CurMp;

        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, SummonReanimated, mob.ObjectId, Ct));
        Assert.Equal(SummonReanimated, owner.Player.Intent.PendingCastSkillId);
        Assert.Equal(mob.ObjectId, owner.Player.Intent.ApproachTargetId);
        Assert.Equal(mpBefore, owner.Player.CurMp);
    }
}