using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Siege;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>PR #1553 Claude v3 review: integration tests for aCis skill reflect wiring.</summary>
public sealed class ZoneWorldAcisSkillReflectPrBV3Tests
{
    const int Gludio = 1;
    const int PvpX = 49_000;
    const int PvpY = 50_000;
    const int PvpZ = -3000;
    const int LeatherShield = 18;
    const int WindStrike = 1177;
    const int CurseWeakness = 1164;
    const int PowerStrike = 3;
    const int ManaBurn = 1398;
    const int BlindingBlow = 321;
    const int PoisonousCloud = 1167;
    const int PhysicalMirror = 350;
    const int MagicalMirror = 351;
    const int ShieldOfRevenge = 439;
    const int Counterattack = 447;

    static SkillStatFunc ReflectMagic100 => new(CombatStat.ReflectSkillMagic, 'a', [100]);
    static SkillStatFunc VengeanceMagic100 => new(CombatStat.VengeanceMdam, 'a', [100]);

    /// <summary>High rolls so physical skill evasion fails; trailing 0s satisfy aCis reflect/vengeance checks.</summary>
    static readonly Random PhysicalHitThenReflectRandom =
        new ScriptedCombatRandom(99, 99, 99, 99, 99, 99, 99, 0, 0);

    static async Task EquipShieldAsync(NetTestKit kit, ZoneEntity player)
    {
        Assert.Null(await kit.World.TryGiveItemAsync(player.Session!, LeatherShield, 1, CancellationToken.None));
        int slot = player.Inventory.Items.Single(i => i.ItemId == LeatherShield).ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(player.Session!, slot, CancellationToken.None));
    }

    static async Task EquipSwordAsync(NetTestKit kit, ZoneEntity player)
    {
        const int shortSword = 1;
        Assert.Null(await kit.World.TryGiveItemAsync(player.Session!, shortSword, 1, CancellationToken.None));
        int slot = player.Inventory.Items.Single(i => i.ItemId == shortSword).ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(player.Session!, slot, CancellationToken.None));
    }

    static async Task EquipDaggerAsync(NetTestKit kit, ZoneEntity player)
    {
        const int dagger = 10;
        Assert.Null(await kit.World.TryGiveItemAsync(player.Session!, dagger, 1, CancellationToken.None));
        int slot = player.Inventory.Items.Single(i => i.ItemId == dagger).ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(player.Session!, slot, CancellationToken.None));
    }

    static void ApplyMirrorBuff(NetTestKit kit, ZoneEntity bearer, int mirrorSkillId, long now)
    {
        var mirror = kit.Game.Skills.Require(mirrorSkillId);
        mirror.TryLevelData(1, out var mirrorLv);
        Assert.True(kit.World.TestApplyAbnormalFromSkill(mirror, mirrorLv, bearer, now, bearer));
    }

    static NpcAiSupportSkill DebuffRow(int skillId, int abnormalSeconds) =>
        new(skillId, 1, 0, 0, 0, AbnormalTimeSeconds: abnormalSeconds);

    [Fact]
    public async Task Magic_vengeance_white_players_flags_caster_not_defender()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        Assert.False(kit.World.Peace.Contains(attacker.X, attacker.Y, attacker.Z));
        attacker.MaxHp = attacker.CurHp = 50_000;
        defender.TestCombatFuncs = [VengeanceMagic100];
        attacker.KnownSkills[WindStrike] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, WindStrike, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.True(attacker.PvpFlagged);
        Assert.False(defender.PvpFlagged);
    }

    [Fact]
    public void Mob_caster_vengeance_kill_grants_defender_damage_credit()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: new Random(1)));
        long now = 1_700_000_000_000;
        var mob = world.SpawnMonsterAt(20_001, PvpX, PvpY, PvpZ)!;
        mob.MaxHp = mob.CurHp = 50;
        mob.Level = 10;
        var defender = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MaxHp = 5000,
            CurHp = 5000,
            PAtk = 500,
            X = PvpX + 10,
            Y = PvpY,
            Z = PvpZ,
        };
        world.PlaceEntity(defender);
        int counter = ZoneCombat.AcisVengeanceCounterDamage(500, 100);
        world.TestApplyAcisSkillVengeanceDamage(defender, mob, counter, skillId: PowerStrike, now);
        Assert.True(mob.Dead);
        Assert.True(mob.DamageBy.TryGetValue(defender.ObjectId, out long dmg) && dmg > 0);
    }

    [Fact]
    public void Summon_caster_vengeance_kills_summon_without_flagging_owner()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: new AlwaysLandCombatRandom()));
        long now = 1_700_000_000_000;
        const int servitorSkill = 1111;
        var owner = new ZoneEntity
        {
            ObjectId = 10,
            Kind = ZoneEntityKind.Player,
            Level = 40,
            MaxHp = 2000,
            CurHp = 2000,
            X = PvpX,
            Y = PvpY,
            Z = PvpZ,
            PvpFlagged = false,
        };
        var defender = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MaxHp = 5000,
            CurHp = 5000,
            PAtk = 800,
            PDef = 200,
            X = PvpX + 20,
            Y = PvpY,
            Z = PvpZ,
        };
        world.PlaceEntity(owner);
        world.PlaceEntity(defender);
        var summon = world.SpawnServitor(owner, servitorSkill, 1);
        Assert.NotNull(summon);
        summon!.MaxHp = summon.CurHp = 100;
        int counter = ZoneCombat.AcisVengeanceCounterDamage(800, 200);
        world.TestApplyAcisSkillVengeanceDamage(defender, summon, counter, skillId: PowerStrike, now);
        Assert.True(summon.Dead);
        Assert.False(owner.PvpFlagged);
    }

    [Fact]
    public async Task Physical_vengeance_via_power_strike_uses_acis_counter_formula()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(), expertisePenalty: false);
        var (_, attacker) = await kit.EnterAsync(classId: 0, race: 0, level: 40, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 0, race: 0, level: 1, x: PvpX + 40, y: PvpY, z: PvpZ);
        await EquipSwordAsync(kit, attacker);
        ApplyMirrorBuff(kit, defender, Counterattack, 1_700_000_000_000);
        attacker.KnownSkills[PowerStrike] = 4;
        attacker.MaxHp = attacker.CurHp = 50_000;
        attacker.MaxCp = attacker.CurCp = 0;
        attacker.MaxMp = 200;
        attacker.CurMp = 200;
        int hpBefore = attacker.CurHp;
        int mpBefore = attacker.CurMp;
        int defenderHpBefore = defender.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, PowerStrike, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        Assert.NotNull(attacker.PendingHit);
        kit.World.ResolvePendingHitNow(attacker);

        Assert.True(defender.CurHp < defenderHpBefore, "Power Strike should damage the defender");
        double defPAtk = kit.World.PlayerStats(defender).PAtkPrecise;
        double atkPDef = kit.World.PlayerStats(attacker).PDefPrecise;
        int expected = ZoneCombat.AcisVengeanceCounterDamage(defPAtk, atkPDef);
        Assert.InRange(hpBefore - attacker.CurHp, expected - 3, expected + 3);
        Assert.True(attacker.CurMp < mpBefore);
    }

    [Fact]
    public void Raid_boss_debuff_on_mirrored_player_does_not_reflect_onto_boss()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: new AlwaysLandCombatRandom()));
        long now = 1_700_000_000_000;
        var raid = world.SpawnMonsterAt(25_001, PvpX, PvpY, PvpZ)!;
        Assert.Equal("RaidBoss", raid.NpcType);
        raid.Level = 80;
        raid.MaxMp = 500;
        raid.CurMp = 500;
        var player = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MaxHp = 3000,
            CurHp = 3000,
            X = PvpX + 40,
            Y = PvpY,
            Z = PvpZ,
        };
        player.TestCombatFuncs = [ReflectMagic100];
        world.PlaceEntity(player);
        var curse = game.Skills.Require(CurseWeakness);
        int abnormalSec = curse.AbnormalTimeSeconds;
        world.TestApplyNpcDebuffSupport(raid, player, DebuffRow(CurseWeakness, abnormalSec), now);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == CurseWeakness);
        Assert.DoesNotContain(raid.Abnormals, a => a.Id == CurseWeakness);
    }

    [Fact]
    public async Task Reflected_debuff_resist_preserves_first_debuff_expiry()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new ResistLandAfterReflectCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        defender.TestCombatFuncs = [ReflectMagic100];
        long now = 1_700_000_000_000;
        var template = kit.Game.Skills.Require(CurseWeakness);
        template.TryLevelData(1, out var levelData);
        Assert.True(kit.World.TestApplyAbnormalFromSkill(template, levelData, attacker, now, defender, force: true));
        long expiryBefore = attacker.Abnormals.Single(a => a.Id == CurseWeakness).ExpiresAtUnixMs;

        attacker.KnownSkills[CurseWeakness] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, CurseWeakness, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Equal(expiryBefore, attacker.Abnormals.Single(a => a.Id == CurseWeakness).ExpiresAtUnixMs);
    }

    [Fact]
    public async Task Mana_burn_reflect_drains_caster_mp_in_pvp_zone()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        defender.TestCombatFuncs = [ReflectMagic100];
        attacker.KnownSkills[ManaBurn] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        int attackerMp = attacker.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(attacker.Session!, ManaBurn, defender.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.True(attacker.CurMp < attackerMp);
    }

    [Fact]
    public async Task Mana_burn_in_peace_zone_does_not_apply()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: attacker.X + 40, y: attacker.Y, z: attacker.Z);
        Assert.True(kit.World.Peace.Contains(attacker.X, attacker.Y, attacker.Z));
        defender.TestCombatFuncs = [ReflectMagic100];
        attacker.KnownSkills[ManaBurn] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        defender.MaxMp = 500;
        defender.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(attacker.Session!, ManaBurn, defender.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Equal(500, defender.CurMp);
    }

    [Fact]
    public async Task Mana_burn_reflect_drains_caster_mp_during_siege_attacker_vs_defender()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(LoadTestCombatSettings.Disabled, siege: SiegeSettings.Mobius, clock: () => clock.Now,
            combatRandom: new AlwaysLandCombatRandom());
        bench.World.Sieges.Find(Gludio)!.SiegeUnixMs = clock.Now.AddDays(2).ToUnixTimeMilliseconds();
        var owner = await SiegeClanLeaderAsync(bench, "burnown", "BurnOwners");
        Assert.True(bench.World.Sieges.TryAdoptOwner(Gludio, owner.ClanId));
        var defender = await SiegeClanLeaderAsync(bench, "burndef", "BurnDef");
        Assert.Null(await bench.World.TrySiegeRegisterAsync(defender.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 0, Joining = 1 }, CancellationToken.None));
        Assert.Null(await bench.World.TrySiegeAnswerAsync(owner.Session,
            new SiegeDefenderAnswerRequestMsg { CastleId = Gludio, ClanId = defender.ClanId, Approved = 1 },
            CancellationToken.None));
        var attacker = await SiegeClanLeaderAsync(bench, "burnatk", "BurnAtk");
        Assert.Null(await bench.World.TrySiegeRegisterAsync(attacker.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, CancellationToken.None));
        Assert.Equal(SiegeStartKind.Started, bench.World.StartSiege(Gludio));
        var spot = CastleData.Default.Find(Gludio)!.OwnerRestart[0];
        attacker.MoveTo(spot.X, spot.Y, spot.Z);
        defender.MoveTo(spot.X + 20, spot.Y, spot.Z);
        bench.World.EnterAoi(attacker.ObjectId, attacker.Player.X, attacker.Player.Y);
        bench.World.EnterAoi(defender.ObjectId, defender.Player.X, defender.Player.Y);
        defender.Player.TestCombatFuncs = [ReflectMagic100];
        attacker.Player.KnownSkills[ManaBurn] = 1;
        attacker.Player.MaxMp = 500;
        attacker.Player.CurMp = 500;
        int attackerMp = attacker.Player.CurMp;

        Assert.Null(await bench.World.TrySkillUseAsync(attacker.Session, ManaBurn, defender.Player.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await bench.World.CompleteCastNowAsync(attacker.Session);

        Assert.True(attacker.Player.CurMp < attackerMp);
    }

    [Fact]
    public async Task Area_debuff_three_victims_only_mirror_holder_reflects()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, caster) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, v1) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 50, y: PvpY, z: PvpZ);
        var (_, v2) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 55, y: PvpY, z: PvpZ);
        var (_, v3) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 60, y: PvpY, z: PvpZ);
        v2.TestCombatFuncs = [ReflectMagic100];
        caster.KnownSkills[CurseWeakness] = 1;
        caster.MaxMp = 500;
        caster.CurMp = 500;

        foreach (var victim in new[] { v1, v2, v3 })
        {
            Assert.Null(await kit.World.TrySkillUseAsync(
                caster.Session!, CurseWeakness, victim.ObjectId, CancellationToken.None, ctrlPressed: true));
            await kit.World.CompleteCastNowAsync(caster.Session!);
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 30_000);
        }

        Assert.Contains(v1.Abnormals, a => a.Id == CurseWeakness);
        Assert.Contains(v3.Abnormals, a => a.Id == CurseWeakness);
        Assert.Contains(caster.Abnormals, a => a.Id == CurseWeakness);
        Assert.DoesNotContain(v2.Abnormals, a => a.Id == CurseWeakness);
    }

    [Fact]
    public async Task Dual_mirror_players_single_reflect_no_ping_pong()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, a) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, b) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        a.TestCombatFuncs = [ReflectMagic100];
        b.TestCombatFuncs = [ReflectMagic100];
        a.KnownSkills[CurseWeakness] = 1;
        a.MaxMp = 500;
        a.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            a.Session!, CurseWeakness, b.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(a.Session!);

        Assert.Contains(a.Abnormals, x => x.Id == CurseWeakness);
        Assert.DoesNotContain(b.Abnormals, x => x.Id == CurseWeakness);
    }

    [Fact]
    public async Task Blow_skill_world_path_vengeance_without_absorb_loop()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(), expertisePenalty: false);
        var (_, attacker) = await kit.EnterAsync(classId: 36, race: 0, level: 40, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 36, race: 0, level: 1, x: PvpX + 40, y: PvpY, z: PvpZ);
        await EquipDaggerAsync(kit, attacker);
        await EquipDaggerAsync(kit, defender);
        await EquipShieldAsync(kit, defender);
        attacker.MaxHp = attacker.CurHp = 80_000;
        attacker.MaxCp = attacker.CurCp = 0;
        attacker.TestCombatFuncs = [new SkillStatFunc(CombatStat.AbsorbDam, 'a', [100])];
        ApplyMirrorBuff(kit, defender, Counterattack, 1_700_000_000_000);
        attacker.KnownSkills[BlindingBlow] = 10;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        int hpBefore = attacker.CurHp;
        int mpBefore = attacker.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, BlindingBlow, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        Assert.NotNull(attacker.PendingHit);
        kit.World.ResolvePendingHitNow(attacker);

        double defPAtk = kit.World.PlayerStats(defender).PAtkPrecise;
        double atkPDef = kit.World.PlayerStats(attacker).PDefPrecise;
        int expected = ZoneCombat.AcisVengeanceCounterDamage(defPAtk, atkPDef);
        Assert.InRange(hpBefore - attacker.CurHp, expected - 3, expected + 3);
        Assert.True(attacker.CurMp < mpBefore);
    }

    [Theory]
    [InlineData(MagicalMirror, CurseWeakness, true)]
    [InlineData(ShieldOfRevenge, PowerStrike, false)]
    [InlineData(PhysicalMirror, PowerStrike, false)]
    [InlineData(Counterattack, PowerStrike, false)]
    public async Task Real_mirror_skills_use_catalog_percentages(int mirrorId, int incomingId, bool expectDebuffOnCaster)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(),
            expertisePenalty: incomingId == PowerStrike ? false : TestHostDefaults.ProductionExpertisePenalty);
        int classId = incomingId == PowerStrike ? 0 : 10;
        if (incomingId == CurseWeakness)
            classId = 10;
        int level = incomingId == PowerStrike ? 40 : 80;
        int defenderLevel = incomingId == PowerStrike ? 1 : level;
        int skillLevel = incomingId == PowerStrike ? 4 : 1;
        var (_, attacker) = await kit.EnterAsync(classId: classId, race: 0, level: level, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: classId, race: 0, level: defenderLevel, x: PvpX + 40, y: PvpY, z: PvpZ);
        if (incomingId == PowerStrike)
        {
            await EquipSwordAsync(kit, attacker);
            await EquipSwordAsync(kit, defender);
        }
        await EquipShieldAsync(kit, defender);
        attacker.MaxHp = attacker.CurHp = 30_000;
        attacker.MaxCp = attacker.CurCp = 0;
        ApplyMirrorBuff(kit, defender, mirrorId, 1_700_000_000_000);

        attacker.KnownSkills[incomingId] = skillLevel;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        int attackerHp = attacker.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, incomingId, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        if (incomingId == PowerStrike)
        {
            Assert.NotNull(attacker.PendingHit);
            kit.World.ResolvePendingHitNow(attacker);
        }
        else
            await kit.World.CompleteCastNowAsync(attacker.Session!);

        if (expectDebuffOnCaster)
            Assert.Contains(attacker.Abnormals, a => a.Id == CurseWeakness);
        else if (mirrorId == PhysicalMirror)
        {
            Assert.True(defender.CurHp < defender.MaxHp);
            Assert.Equal(attackerHp, attacker.CurHp);
        }
        else
        {
            int expected = ZoneCombat.AcisVengeanceCounterDamage(
                kit.World.PlayerStats(defender).PAtkPrecise,
                kit.World.PlayerStats(attacker).PDefPrecise);
            Assert.InRange(attackerHp - attacker.CurHp, expected - 3, expected + 3);
            Assert.NotEqual(attackerHp, attacker.CurHp);
        }
    }

    static async Task<BenchPlayer> SiegeClanLeaderAsync(WorldBench bench, string account, string clanName)
    {
        BenchPlayer leader = await bench.EnterAsync(account, account + "L", level: 40, x: 0, y: 0, z: 0, clearRecorder: false);
        int characterId = leader.Ticket.CharacterId;
        var clan = bench.Store.InsertClan(
            new ClanRecord(0, clanName, 4, characterId, 0, 0, 0,
                [new ClanMemberRecord(characterId, account, account + "L", HumanClasses.Fighter, 40, 0)]),
            new CharacterClanState(account, characterId, 0, 0, 0));
        Assert.NotNull(clan);
        Assert.True(bench.World.ReloadClansFromStore());
        leader.ClanId = clan!.Id;
        return leader;
    }

    sealed class ScriptedCombatRandom : Random
    {
        readonly int[] _values;
        readonly int _fallback;
        int _i;

        public ScriptedCombatRandom(params int[] values) : this(99, values) { }

        public ScriptedCombatRandom(int fallback, params int[] values)
        {
            _fallback = fallback;
            _values = values;
        }

        public override int Next(int maxValue) => maxValue <= 0 ? 0 : Next(0, maxValue);
        public override int Next(int minValue, int maxValue)
        {
            int v = _i < _values.Length ? _values[_i++] : _fallback;
            return Math.Clamp(minValue + v, minValue, maxValue - 1);
        }
    }

    /// <summary>Reflect roll 0 then resist every later land check (99).</summary>
    sealed class ResistLandAfterReflectCombatRandom : Random
    {
        int _reflectRolls;
        public override int Next(int maxValue) => Next(0, maxValue);
        public override int Next(int minValue, int maxValue)
        {
            if (_reflectRolls < 2)
            {
                _reflectRolls++;
                return minValue;
            }
            return maxValue - 1;
        }
    }
}