using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis 382 <c>L2AttackableAI.thinkAttack</c> ranged cast phase + melee flee (FIN-1014 PR 1).
/// </summary>
public sealed class ZoneMobRangedCastAcisTests
{
    const int SeerNpcId = 21_106;
    const int ArcherNpcId = 18_021;
    const int FighterNpcId = 21_102;
    static int _nextObj = 9_101_400;

    sealed class FixedRoll(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }

    static SpawnNpcDefinition MobFromTemplate(int objectId, int npcId, int x, int y, int z, int? maxMp = null)
    {
        var t = NpcCatalog.LoadDefault().Get(npcId);
        return new SpawnNpcDefinition(
            objectId, npcId, t.Name, x, y, z, 0,
            t.Attackable, (int)t.Hp, t.RunSpeed, t.WalkSpeed, 60, 0,
            t.Title, t.Type, t.Level,
            AttackSpeed: t.AttackSpeed, AttackRange: t.AttackRange,
            Aggressive: t.Aggressive, AggroRange: t.AggroRange,
            ClanHelpRange: t.ClanHelpRange, Clans: t.Clans, Dex: t.Dex,
            MaxMp: maxMp ?? (int)t.Mp,
            AiSkills: t.AiSkills, MinSkillChance: 0, MaxSkillChance: 0, Lethalable: t.Lethalable);
    }

    static NetTestKit Kit(SpawnNpcDefinition mob, ulong seed = 42_1014) =>
        new(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["acis-cast"] = new("acis-cast", true, [mob])
            }),
            "acis-cast",
            geo: Geo.GeoEngine.Empty,
            combatRandom: new FixedRoll(0),
            simulationSeed: seed);

    [Fact]
    public void MobTryAcisMeleeFlee_mage_moves_when_inside_close_reach()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, geo: Geo.GeoEngine.Empty);
        long now = 1_000_000;
        var npc = new ZoneEntity { X = 100, Y = 0, Z = 0, CollisionRadius = 11, NpcAiType = NpcAiType.Mage };
        var target = new ZoneEntity { X = 50, Y = 0, Z = 0, CollisionRadius = 9 };
        Assert.True(bench.World.MobTryAcisMeleeFlee(npc, target, 50, now));
    }

    [Fact]
    public void Npc_ai_type_catalog_matches_acis_382_mage_and_archer()
    {
        var catalog = NpcAiTypeCatalog.LoadDefault();
        Assert.Equal(NpcAiType.Mage, catalog.Require(SeerNpcId));
        Assert.Equal(NpcAiType.Archer, catalog.Require(ArcherNpcId));
        Assert.Equal(NpcAiType.Default, catalog.Require(FighterNpcId));
    }

    [Fact]
    public async Task Mage_casts_long_range_skill_before_melee_chase()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        int dist = 320;
        var kit = Kit(MobFromTemplate(mobOid, SeerNpcId, px - dist, py, pz, maxMp: 10_000));
        var (session, player, world, rec) = await Enter(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;
        mob.CurMp = 10_000;

        bool cast = false;
        for (int t = 0; t < 80 && !cast; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            int before = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)).Count;
            world.StepSimulationWithoutEconomyWait();
            foreach (var args in rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)).Skip(before))
            {
                if (args[1] is MagicSkillUseMsg m && m.CasterObjectId == mobOid)
                    cast = true;
            }
        }

        Assert.True(cast, "MAGE mob should open with a long-range cast, not only melee chase");
        Assert.True(PlanarDist(mob!, player) > 150, "player should still be outside melee stack range");
        Assert.Equal(NpcAiType.Mage, mob.NpcAiType);
    }

    [Fact]
    public async Task Archer_flees_when_player_within_60_plus_collision()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = Kit(MobFromTemplate(mobOid, ArcherNpcId, px + 35, py, pz), seed: 7);
        var (_, player, world, _) = await Enter(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        int startX = mob!.X;
        world.SetAggroTarget(mob, player.ObjectId);
        mob.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        for (int t = 0; t < 120; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            world.StepSimulationWithoutEconomyWait();
        }

        Assert.Equal(NpcAiType.Archer, mob.NpcAiType);
        Assert.True(Math.Abs(mob.X - startX) >= 80, $"archer should flee away from player (deltaX={mob.X - startX})");
    }

    [Fact]
    public async Task Mage_mob_materializes_mage_ai_and_accepts_flee_check()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = Kit(MobFromTemplate(mobOid, SeerNpcId, px + 35, py, pz, maxMp: 0), seed: 99);
        var (_, player, world, _) = await Enter(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        Assert.Equal(NpcAiType.Mage, mob!.NpcAiType);
        mob.CurMp = 0;
        long now = kit.Now.ToUnixTimeMilliseconds();
        double dist = PlanarDist(mob, player);
        Assert.True(dist <= 60 + mob.CollisionRadius + player.CollisionRadius);
        Assert.True(world.MobTryAcisMeleeFlee(mob, player, dist, now));
    }

    [Fact]
    public async Task Fighter_melee_fallback_when_out_of_cast_options()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var fighter = MobFromTemplate(mobOid, FighterNpcId, px - 35, py, pz) with { AiSkills = null };
        var kit = Kit(fighter, seed: 0);
        var (_, player, world, rec) = await Enter(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        bool swung = false;
        for (int t = 0; t < 200 && !swung; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            int before = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Count;
            world.StepSimulationWithoutEconomyWait();
            swung = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Skip(before)
                .Any(a => a[1] is AttackMsg atk && atk.AttackerObjectId == mobOid);
        }

        Assert.True(swung, "DEFAULT fighter should still reach melee swing when no cast applies");
        Assert.Equal(NpcAiType.Default, mob.NpcAiType);
    }

    static async Task<(ZoneSession Session, ZoneEntity Player, ZoneWorld World, NetBridgeRecorder Rec)> Enter(
        NetTestKit kit, int x, int y, int z)
    {
        var (session, player) = await kit.EnterAsync(x: x, y: y, z: z);
        return (session, player, kit.World, kit.Record());
    }

    static double PlanarDist(ZoneEntity a, ZoneEntity b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}