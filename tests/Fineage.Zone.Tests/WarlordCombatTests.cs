using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Warlord pole AoE damage skills and polearm cleave (Mobius CT0 Interlude): multi-target
/// <see cref="HostileAffectTargets"/> at skill hit time and <c>doAttackHitByPole</c> splash.
/// </summary>
public sealed class WarlordCombatTests
{
    const int Warlord = 3;
    const int Whirlwind = 36;
    const int WildSweep = 245;
    const int GreatSpear = 16;
    const int SquiresSword = 2369;
    const int MobFront = 9_403_001;
    const int MobSide = 9_403_002;
    const int MobBehind = 9_403_003;
    const int MobFar = 9_403_004;
    const int ShockBlast = 361;
    const int Tempest = 1176;
    const int MerchantNpcId = 9_403_010;
    const int SummonKat = 1111;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static NetTestKit Kit()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobFront, 90000 + 3001, "Front",
                px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobSide, 90000 + 3002, "Side",
                px + 50, py + 40, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobBehind, 90000 + 3003, "Behind",
                px - 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobFar, 90000 + 3004, "Far",
                px + 600, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MerchantNpcId, 90000 + 3010, "Trader",
                px + 30, py, pz, 0, true, 50_000, 1f, 1f, 60, 0, "", "Folk",
                Level: 70, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["warlord"] = new("warlord", true, npcs)
            }),
            "warlord",
            geo: Fineage.Zone.Geo.GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> EnterWarlordAsync(
        bool pole = true)
    {
        var kit = Kit();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 5000;
        player.KnownSkills[Whirlwind] = 5;
        player.KnownSkills[WildSweep] = 5;
        player.KnownSkills[ShockBlast] = 1;
        var bag = player.Inventory!;
        if (pole)
            bag.Equip(bag.Add(GreatSpear));
        else
            bag.Equip(bag.Add(SquiresSword));
        kit.World.RefreshGearSkills(player);
        foreach (int id in new[] { MobFront, MobSide, MobBehind, MobFar })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 80_000;
        }
        return (kit, session, player, rec);
    }

    static async Task CastAndResolveAsync(NetTestKit kit, ZoneSession session, ZoneEntity player, int skillId, int targetId = 0)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(3);
        kit.World.ResolvePendingHitNow(player);
    }

    [Fact]
    public async Task Equipped_pole_grants_multi_attack_from_item_skill()
    {
        var (kit, _, player, _) = await EnterWarlordAsync();
        Assert.Equal(4, kit.World.PlayerAtkCountMax(player)); // aCis 0 + 3599(+4)
    }

    [Fact]
    public async Task Whirlwind_aura_without_target_hits_nearby_mobs_not_far_ones()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        int hpSide = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;
        int hpFar = kit.World.TryGetEntityById(MobFar, out var far) ? far!.CurHp : 0;

        await CastAndResolveAsync(kit, session, player, Whirlwind, targetId: 0);

        Assert.True(front!.CurHp < hpFront);
        Assert.True(side!.CurHp < hpSide);
        Assert.True(behind!.CurHp < hpBehind);
        Assert.Equal(hpFar, far!.CurHp);

        var launched = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .Single(a => (int)a[2]! == Whirlwind);
        var hits = Assert.IsType<SkillHitRow[]>(launched[5]);
        Assert.True(hits.Length >= 3);
    }

    [Fact]
    public async Task Wild_sweep_front_area_hits_in_front_not_behind()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, CancellationToken.None));
        session.SelectedTargetId = MobFront;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;

        await CastAndResolveAsync(kit, session, player, WildSweep, MobFront);

        Assert.True(front!.CurHp < hpFront);
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Wild_sweep_affect_is_centered_on_primary_not_caster()
    {
        var (kit, _, player, _) = await EnterWarlordAsync();
        Assert.True(kit.World.TryGetEntityById(MobFront, out var primary));
        int px = player.X;
        int py = player.Y;
        var beyond = new ZoneEntity
        {
            ObjectId = 9_403_099,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20001,
            NpcType = "Monster",
            Attackable = true,
            Level = 20,
            X = px + 120,
            Y = py,
            Z = NetTestKit.ElfZ,
            MaxHp = 80_000,
            CurHp = 80_000
        };
        kit.World.PlaceEntity(beyond);
        kit.World.EnterAoi(beyond.ObjectId, beyond.X, beyond.Y);
        player.Heading = ZoneCombat.HeadingFrom(px, py, primary!.X, primary.Y);
        var ids = kit.World.HostileAffectTargetIds(player, primary, WildSweep);
        Assert.Contains(MobFront, ids);
        Assert.Contains(beyond.ObjectId, ids);
    }

    [Fact]
    public async Task Wild_sweep_in_range_damages_primary_and_side_not_behind_caster()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, CancellationToken.None));
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        int hpSide = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;

        await CastAndResolveAsync(kit, session, player, WildSweep, MobFront);

        Assert.True(front!.CurHp < hpFront);
        Assert.True(side!.CurHp < hpSide);
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Wild_sweep_with_back_turned_to_target_still_damages_primary()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, player.X, player.Y - 100);

        await CastAndResolveAsync(kit, session, player, WildSweep, MobFront);

        Assert.True(front!.CurHp < hpFront);
    }

    [Fact]
    public async Task Pole_swing_splashes_side_target_without_extra_attack_hits_on_primary_packet()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        rec.Calls.Clear();
        session.SelectedTargetId = MobFront;
        int hpSide = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;

        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        var playerSwings = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Where(a => ((AttackMsg)a[1]!).AttackerObjectId == player.ObjectId)
            .Select(a => (AttackMsg)a[1]!)
            .ToList();
        Assert.NotEmpty(playerSwings);
        Assert.All(playerSwings, s => Assert.Null(s.SecondHit));
        Assert.True(side!.CurHp < hpSide, "side mob in frontal arc should take splash damage");
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Shock_blast_aborts_when_area_primary_dies_before_hit()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        player.MaxHp = player.CurHp = 20_000;
        int hpNear = kit.World.TryGetEntityById(MobFront, out var near) ? near!.CurHp : 0;
        Assert.True(kit.World.TryGetEntityById(MobFar, out var far));

        Assert.Null(await kit.World.TrySkillUseAsync(session, ShockBlast, MobFar, CancellationToken.None));
        far!.CurHp = 0;
        far.Dead = true;
        kit.Now = kit.Now.AddSeconds(5);
        kit.World.ResolvePendingHitNow(player);

        Assert.Equal(hpNear, near!.CurHp);
    }

    [Fact]
    public async Task Whirlwind_soulshot_applies_to_every_launched_row_and_spends_once()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        player.SoulshotCharged = true;
        await CastAndResolveAsync(kit, session, player, Whirlwind, targetId: 0);

        var launched = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .Single(a => (int)a[2]! == Whirlwind);
        var hits = Assert.IsType<SkillHitRow[]>(launched[5]);
        Assert.True(hits.Length >= 3);
        Assert.All(hits, h => Assert.NotEqual(0, h.Flags & ZoneCombat.HitFlagSoulshot));
        Assert.False(player.SoulshotCharged);
    }

    [Fact]
    public async Task Whirlwind_with_distant_selected_target_hits_nearby_without_abort()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        session.SelectedTargetId = MobFar;
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        int hpFar = kit.World.TryGetEntityById(MobFar, out var far) ? far!.CurHp : 0;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Whirlwind, MobFar, CancellationToken.None));
        Assert.Equal(0, player.Intent.ApproachTargetId);

        kit.Now = kit.Now.AddSeconds(3);
        kit.World.ResolvePendingHitNow(player);

        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.True(front!.CurHp < hpFront);
        Assert.Equal(hpFar, far!.CurHp);
    }

    /// <summary>
    /// Mobius CT0 Wild Sweep (245) is <c>FRONT_AREA</c> with <c>castRange 40</c>, not <c>FRONT_AURA</c> / self-centred
    /// like Whirlwind. A primary at <see cref="MobFar"/> (+600) must walk into range; no instant cast or front-arc hits.
    /// </summary>
    [Fact]
    public async Task Wild_sweep_with_distant_primary_queues_approach_instead_of_self_centered_front_hits()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, CancellationToken.None));
        session.SelectedTargetId = MobFar;
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;

        Assert.Null(await kit.World.TrySkillUseAsync(session, WildSweep, MobFar, CancellationToken.None));
        Assert.Equal(MobFar, player.Intent.ApproachTargetId);
        Assert.Equal(WildSweep, player.Intent.PendingCastSkillId);
        Assert.Equal(MobFar, player.Intent.PendingCastTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));

        kit.Now = kit.Now.AddSeconds(3);
        kit.World.ResolvePendingHitNow(player);

        Assert.Equal(hpFront, front!.CurHp);
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Physical_aoe_consumes_only_soulshot_when_both_shots_are_charged()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        player.SoulshotCharged = true;
        player.SpiritshotCharge = 2;
        await CastAndResolveAsync(kit, session, player, Whirlwind, targetId: 0);
        Assert.False(player.SoulshotCharged);
        Assert.Equal(2, player.SpiritshotCharge);
    }

    [Fact]
    public async Task Magic_area_consumes_only_spiritshot_when_both_shots_are_charged()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        player.KnownSkills[Tempest] = 1;
        player.SoulshotCharged = true;
        player.SpiritshotCharge = 2;
        await CastAndResolveAsync(kit, session, player, Tempest, MobFront);
        Assert.True(player.SoulshotCharged);
        Assert.Equal(0, player.SpiritshotCharge);
    }

    [Fact]
    public async Task Ctrl_shock_blast_on_flagged_enemy_servitor_hits_the_servitor()
    {
        var kit = Kit();
        var (attackerS, attacker) = await kit.EnterAsync(classId: Warlord, race: 0, level: 77,
            x: NetTestKit.CombatX, y: NetTestKit.CombatY, z: NetTestKit.CombatZ);
        attacker.MaxHp = attacker.CurHp = 20_000;
        attacker.CurMp = attacker.MaxMp = 5000;
        attacker.KnownSkills[ShockBlast] = 1;
        attacker.Inventory!.Equip(attacker.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(attacker);
        var (enemyS, enemy) = await kit.EnterAsync(classId: 0,
            x: NetTestKit.CombatX + 50, y: NetTestKit.CombatY, z: NetTestKit.CombatZ);
        Assert.False(enemy.PvpFlagged);
        enemy.KnownSkills[SummonKat] = 1;
        var kat = kit.World.SpawnServitor(enemy, SummonKat, 1)!;
        kat.MaxHp = kat.CurHp = 50_000;
        foreach (int id in new[] { MobFront, MobFar })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 80_000;
        }
        int katHp = kat.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(attackerS, ShockBlast, kat.ObjectId, CancellationToken.None, ctrlPressed: true));
        kit.Now = kit.Now.AddSeconds(5);
        kit.World.ResolvePendingHitNow(attacker);

        Assert.True(kat.CurHp < katHp);
    }

    [Fact]
    public async Task Whirlwind_does_not_damage_folk_merchant_or_own_servitor()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        kat.MaxHp = kat.CurHp = 50_000;
        Assert.True(kit.World.TryGetEntityById(MerchantNpcId, out var trader));
        trader!.MaxHp = trader.CurHp = 50_000;
        int katHp = kat.CurHp;
        int traderHp = trader.CurHp;

        await CastAndResolveAsync(kit, session, player, Whirlwind, targetId: 0);

        Assert.Equal(katHp, kat.CurHp);
        Assert.Equal(traderHp, trader.CurHp);
    }

    [Fact]
    public async Task Whirlwind_does_not_damage_party_mate_servitor()
    {
        var kit = Kit();
        var (leaderS, leader) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        leader.CurMp = leader.MaxMp = 5000;
        leader.KnownSkills[Whirlwind] = 5;
        leader.Inventory!.Equip(leader.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(leader);
        var (mateS, mate) = await kit.EnterAsync(classId: 0, x: NetTestKit.ElfX + 40, y: NetTestKit.ElfY, z: NetTestKit.ElfZ);
        mate.KnownSkills[SummonKat] = 1;
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, 0, CancellationToken.None));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, CancellationToken.None));
        var kat = kit.World.SpawnServitor(mate, SummonKat, 1)!;
        kat.MaxHp = kat.CurHp = 50_000;
        foreach (int id in new[] { MobFront, MobSide, MobBehind })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 80_000;
        }
        int katHp = kat.CurHp;

        await CastAndResolveAsync(kit, leaderS, leader, Whirlwind, targetId: 0);

        Assert.Equal(katHp, kat.CurHp);
    }

    [Fact]
    public async Task Whirlwind_in_peace_zone_does_not_damage_enemy_servitor()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var kit = new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["peace_warlord"] = new("peace_warlord", true, [])
            }),
            "peace_warlord",
            geo: Fineage.Zone.Geo.GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        kit.World.Peace = new PeaceZones([
            new PeaceZone
            {
                Name = "test_peace",
                MinZ = pz - 500,
                MaxZ = pz + 500,
                Nodes = [(px - 200, py - 200), (px + 200, py - 200), (px + 200, py + 200), (px - 200, py + 200)],
                MinX = px - 200,
                MaxX = px + 200,
                MinY = py - 200,
                MaxY = py + 200,
            }
        ]);
        var (casterS, caster) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60, x: px, y: py, z: pz);
        caster.CurMp = caster.MaxMp = 5000;
        caster.KnownSkills[Whirlwind] = 5;
        caster.Inventory!.Equip(caster.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(caster);
        var (enemyS, enemy) = await kit.EnterAsync(classId: 0, x: px + 60, y: py, z: pz);
        enemy.PvpFlagged = true;
        enemy.KnownSkills[SummonKat] = 1;
        var kat = kit.World.SpawnServitor(enemy, SummonKat, 1)!;
        kat.MaxHp = kat.CurHp = 50_000;
        Assert.True(kit.World.Peace.Contains(caster.X, caster.Y, caster.Z));
        int katHp = kat.CurHp;

        await CastAndResolveAsync(kit, casterS, caster, Whirlwind, targetId: 0);

        Assert.Equal(katHp, kat.CurHp);
    }
}