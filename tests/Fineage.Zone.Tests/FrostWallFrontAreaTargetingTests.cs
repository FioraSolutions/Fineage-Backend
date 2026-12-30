using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius CT0 <c>FrontArea</c> / Frost Wall (1174) and NPC Frost Wall (4477): <c>castRange ≥ 0</c> needs a selected
/// attackable primary; <c>MagicSkillUse.TargetObjectId</c> names that mob, not the caster. Affect radius is around the
/// primary; the frontal arc is relative to the caster.
/// </summary>
public sealed class FrostWallFrontAreaTargetingTests
{
    const int FrostWall = 1174;
    const int IceBolt = 1184;
    const int Whirlwind = 36;
    const int NpcFrostWall = 4477;
    const int MobInFront = 9_500_101;
    const int MobBehind = 9_500_102;
    const int MobBeyondCaster = 9_500_103;
    const int MobNearFront = 9_500_104;
    const int WindOfForce = 4128;
    const int FarMob = 9_500_201;
    const int NpcCaster = 9_500_301;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static void PlaceMob(NetTestKit kit, ZoneEntity npc)
    {
        kit.World.PlaceEntity(npc);
        kit.World.EnterAoi(npc.ObjectId, npc.X, npc.Y);
        kit.World.FanoutSpawnedNpc(npc);
    }

    static SpawnNpcDefinition SpawnedGremlin(int objectId, int x, int y, int z = 0) =>
        new(objectId, 90000 + objectId % 1000, "Gremlin", x, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
            Level: 50, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
            Lethalable: true);

    static ZoneEntity Gremlin(int objectId, int x, int y) => new()
    {
        ObjectId = objectId,
        Kind = ZoneEntityKind.Npc,
        NpcId = 20001,
        NpcType = "Monster",
        Attackable = true,
        Level = 50,
        X = x,
        Y = y,
        Z = 0,
        MaxHp = 50_000,
        CurHp = 50_000
    };

    static async Task CastAndResolveAsync(NetTestKit kit, ZoneSession session, ZoneEntity player, int skillId, int targetId)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(4);
        kit.World.ResolvePendingHitNow(player);
    }

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec, ZoneSession Session, ZoneEntity Player)> SetupPlayerAsync(
        bool farMob = false,
        bool combatMobs = false)
    {
        const int px = 10_000;
        const int py = 10_000;
        var npcs = new List<SpawnNpcDefinition>();
        if (farMob)
            npcs.Add(SpawnedGremlin(FarMob, px + 700, py));
        if (combatMobs)
        {
            npcs.Add(SpawnedGremlin(MobInFront, px + 30, py));
            npcs.Add(SpawnedGremlin(MobNearFront, px + 60, py + 35));
            npcs.Add(SpawnedGremlin(MobBehind, px, py - 80));
            npcs.Add(SpawnedGremlin(MobBeyondCaster, px + 230, py));
        }

        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["frost"] = new("frost", true, npcs)
            }),
            "frost",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 74, x: px, y: py, z: 0);
        player.CurMp = player.MaxMp = 5000;
        return (kit, rec, session, player);
    }

    [Fact]
    public void Frost_wall_catalog_matches_pinned_mobius_ct0()
    {
        var skill = GameData.LoadDefault().Skills.Find(FrostWall);
        Assert.NotNull(skill);
        Assert.Equal("FRONT_AREA", skill!.TargetType);
        Assert.Equal(40, skill.CastRange);
    }

    [Fact]
    public async Task Frost_wall_without_target_refuses_without_magic_skill_use()
    {
        var (kit, rec, session, player) = await SetupPlayerAsync();
        player.KnownSkills[FrostWall] = 1;
        rec.Calls.Clear();
        var refused = await kit.World.TrySkillUseAsync(session, FrostWall, 0, CancellationToken.None);
        Assert.Equal(SkillProtocol.Target, refused);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
    }

    [Fact]
    public async Task Frost_wall_with_dead_target_refuses_without_magic_skill_use()
    {
        var (kit, rec, session, player) = await SetupPlayerAsync();
        var dead = Gremlin(MobInFront, player.X + 30, player.Y);
        dead.CurHp = 0;
        dead.Dead = true;
        PlaceMob(kit, dead);
        player.KnownSkills[FrostWall] = 1;
        rec.Calls.Clear();
        var refused = await kit.World.TrySkillUseAsync(session, FrostWall, MobInFront, CancellationToken.None);
        Assert.Equal(SkillProtocol.Target, refused);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
    }

    [Fact]
    public async Task Frost_wall_in_cast_range_targets_mob_not_caster()
    {
        var (kit, rec, session, player) = await SetupPlayerAsync();
        // 30 units apart: within Mobius castRange 40 plus default collision radii (SkillCastReach).
        var mob = Gremlin(MobInFront, player.X + 30, player.Y);
        PlaceMob(kit, mob);
        player.KnownSkills[FrostWall] = 1;
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, FrostWall, MobInFront, CancellationToken.None));
        var use = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(FrostWall, use.SkillId);
        Assert.Equal(mob.ObjectId, use.TargetObjectId);
        Assert.NotEqual(player.ObjectId, use.TargetObjectId);
    }

    [Fact]
    public async Task Front_area_affect_skips_mobs_behind_caster()
    {
        var (kit, _, _, player) = await SetupPlayerAsync();
        var primary = Gremlin(MobInFront, player.X, player.Y + 50);
        var behind = Gremlin(MobBehind, player.X, player.Y - 80);
        PlaceMob(kit, primary);
        PlaceMob(kit, behind);
        player.KnownSkills[FrostWall] = 1;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, primary.X, primary.Y);
        var ids = kit.World.HostileAffectTargetIds(player, primary, FrostWall);
        Assert.Contains(MobInFront, ids);
        Assert.DoesNotContain(MobBehind, ids);
    }

    [Fact]
    public async Task Aura_skill_still_casts_without_selected_target()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(), "elven_starting",
            geo: GeoEngine.Empty, combatRandom: new AlwaysRoll());
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 3, level: 60);
        player.CurMp = player.MaxMp = 5000;
        player.KnownSkills[Whirlwind] = 5;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(16));
        kit.World.RefreshGearSkills(player);
        session.SelectedTargetId = 0;
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, Whirlwind, 0, CancellationToken.None));
        var use = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(player.ObjectId, use.TargetObjectId);
    }

    [Fact]
    public async Task Out_of_range_frost_wall_queues_approach_like_ice_bolt()
    {
        var (kit, rec, session, player) = await SetupPlayerAsync(farMob: true);
        player.KnownSkills[FrostWall] = 1;
        player.KnownSkills[IceBolt] = 1;
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, FrostWall, FarMob, CancellationToken.None));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
        Assert.Equal(FrostWall, player.Intent.PendingCastSkillId);
        Assert.Equal(FarMob, player.Intent.PendingCastTargetId);
        Assert.True(player.MoveActive || player.Intent.PendingCastAtUnixMs > 0);

        Assert.True(kit.World.TryGetEntityById(FarMob, out var far));
        kit.World.TeleportPlayer(session, far!.X - 25, far.Y, far.Z);
        player.Intent.ClearApproach();
        player.MoveActive = false;
        rec.Calls.Clear();
        Assert.Null(await kit.World.TrySkillUseAsync(session, FrostWall, FarMob, CancellationToken.None));
        var use = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(FrostWall, use.SkillId);
        Assert.Equal(FarMob, use.TargetObjectId);

        player.Intent.PendingCastSkillId = 0;
        player.Intent.PendingCastTargetId = 0;
        player.Intent.PendingCastAtUnixMs = 0;
        player.MoveActive = false;
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, IceBolt, FarMob, CancellationToken.None));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
        Assert.Equal(IceBolt, player.Intent.PendingCastSkillId);
        Assert.Equal(FarMob, player.Intent.PendingCastTargetId);
    }

    [Fact]
    public async Task Frost_wall_affect_is_centered_on_primary_not_caster()
    {
        var (kit, _, _, player) = await SetupPlayerAsync();
        var primary = Gremlin(MobInFront, player.X + 30, player.Y);
        var beyondCaster = Gremlin(MobBeyondCaster, player.X + 230, player.Y);
        PlaceMob(kit, primary);
        PlaceMob(kit, beyondCaster);
        player.KnownSkills[FrostWall] = 1;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, primary.X, primary.Y);
        var ids = kit.World.HostileAffectTargetIds(player, primary, FrostWall);
        Assert.Contains(MobInFront, ids);
        Assert.Contains(MobBeyondCaster, ids);
    }

    [Fact]
    public async Task Frost_wall_in_range_damages_primary_and_front_mob_not_behind_caster()
    {
        var (kit, _, session, player) = await SetupPlayerAsync(combatMobs: true);
        Assert.True(kit.World.TryGetEntityById(MobInFront, out var primary));
        Assert.True(kit.World.TryGetEntityById(MobNearFront, out var nearFront));
        Assert.True(kit.World.TryGetEntityById(MobBehind, out var behind));
        player.KnownSkills[FrostWall] = 1;
        int hpPrimary = primary!.CurHp;
        int hpNear = nearFront!.CurHp;
        int hpBehind = behind!.CurHp;

        await CastAndResolveAsync(kit, session, player, FrostWall, MobInFront);

        Assert.True(primary.CurHp < hpPrimary);
        Assert.True(nearFront.CurHp < hpNear);
        Assert.Equal(hpBehind, behind.CurHp);
    }

    [Fact]
    public async Task Frost_wall_with_back_turned_to_target_still_damages_primary()
    {
        var (kit, _, session, player) = await SetupPlayerAsync(combatMobs: true);
        Assert.True(kit.World.TryGetEntityById(MobInFront, out var primary));
        player.KnownSkills[FrostWall] = 1;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, player.X, player.Y - 100);
        int hpPrimary = primary!.CurHp;

        await CastAndResolveAsync(kit, session, player, FrostWall, MobInFront);

        Assert.True(primary.CurHp < hpPrimary);
    }

    [Fact]
    public void Front_aura_catalog_uses_front_arc_around_caster()
    {
        var skill = GameData.LoadDefault().Skills.Find(WindOfForce);
        Assert.NotNull(skill);
        Assert.Equal("FRONT_AURA", skill!.TargetType);
    }

    [Fact]
    public async Task Front_aura_without_target_hits_in_front_not_behind_caster()
    {
        var (kit, _, _, player) = await SetupPlayerAsync();
        var front = Gremlin(MobInFront, player.X + 50, player.Y);
        var behind = Gremlin(MobBehind, player.X, player.Y - 80);
        PlaceMob(kit, front);
        PlaceMob(kit, behind);
        player.KnownSkills[WindOfForce] = 1;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, front.X, front.Y);
        var ids = kit.World.HostileAffectTargetIds(player, primary: null, WindOfForce);
        Assert.Contains(MobInFront, ids);
        Assert.DoesNotContain(MobBehind, ids);
    }

    [Fact]
    public async Task Front_aura_primary_behind_caster_is_still_filtered_by_front_arc()
    {
        var (kit, _, _, player) = await SetupPlayerAsync();
        var behind = Gremlin(MobBehind, player.X, player.Y - 80);
        PlaceMob(kit, behind);
        player.KnownSkills[WindOfForce] = 1;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, player.X + 100, player.Y);
        var ids = kit.World.HostileAffectTargetIds(player, behind, WindOfForce);
        Assert.DoesNotContain(MobBehind, ids);
    }

    [Fact]
    public async Task Npc_frost_wall_names_hate_target_on_magic_skill_use()
    {
        var template = NpcCatalog.LoadDefault().Get(20084) with
        {
            AiSkills = [new NpcAiSkill(NpcFrostWall, 1)],
            MinSkillChance = 100,
            MaxSkillChance = 100
        };
        var row = SpawnCatalog.FromTemplate(NpcCaster, template, 10_000, 10_000, 0, heading: 0);
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["npcfrost"] = new("npcfrost", true, [row])
            }),
            "npcfrost",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(NpcCaster, out var npc));
        var (session, victim) = await kit.EnterAsync(classId: 25, x: npc.X - 25, y: npc.Y, z: 0);
        victim.MaxHp = victim.CurHp = 50_000;
        npc.CurMp = npc.MaxMp = 10_000;
        npc.Heading = ZoneCombat.HeadingFrom(npc.X, npc.Y, victim.X, victim.Y);
        kit.World.SetAggroTarget(npc, victim.ObjectId);
        npc.NextMobAttackMs = 0;
        rec.Calls.Clear();
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 100);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        var use = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(c => Assert.IsType<MagicSkillUseMsg>(c[1]))
            .Single(m => m.SkillId == NpcFrostWall && m.CasterObjectId == npc.ObjectId);
        Assert.Equal(victim.ObjectId, use.TargetObjectId);
        Assert.NotEqual(npc.ObjectId, use.TargetObjectId);
    }
}