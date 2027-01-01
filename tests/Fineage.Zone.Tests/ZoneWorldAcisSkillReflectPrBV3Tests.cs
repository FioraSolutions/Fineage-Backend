using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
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
    const int ShieldBash = 352;
    const int SwordSymphony = 98;
    const int SonicBlaster = 6;
    const int DoubleSonicSlash = 5;
    const int KatanaDual = 2523;
    const int AuraFlare = 1231;
    const int PhysicalMirror = 350;
    const int MagicalMirror = 351;
    const int ShieldOfRevenge = 439;
    const int Counterattack = 447;
    const int SummonKat = 1111;
    const int Gladiator = 2;
    const int Paladin = 5;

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

    static async Task EquipDualSwordsAsync(NetTestKit kit, ZoneEntity player)
    {
        Assert.Null(await kit.World.TryGiveItemAsync(player.Session!, KatanaDual, 1, CancellationToken.None));
        int slot = player.Inventory.Items.Single(i => i.ItemId == KatanaDual).ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(player.Session!, slot, CancellationToken.None));
    }

    static void ApplyMirrorBuff(NetTestKit kit, ZoneEntity bearer, int mirrorSkillId, long now)
    {
        var mirror = kit.Game.Skills.Require(mirrorSkillId);
        mirror.TryLevelData(1, out var mirrorLv);
        Assert.True(kit.World.TestApplyAbnormalFromSkill(mirror, mirrorLv, bearer, now, bearer));
    }

    static (int CastMpCost, int BurnPower) ManaBurnReflectCosts(ZoneWorld world, ZoneEntity attacker, GameData game) =>
        AcisManaDamTestHelpers.ManaBurnCosts(world, attacker, attacker, game, ManaBurn);

    static double StatPct(ZoneWorld world, ZoneEntity bearer, CombatStat stat) =>
        world.PlayerStatMods(bearer).Apply(stat, 0d);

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

    static IEnumerable<int> SystemMessageRecipients(NetBridgeRecorder rec, int messageId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(a => ((SystemMessageMsg)a[1]!).Id == messageId)
            .SelectMany(a => (IReadOnlyList<int>)a[0]!);

    [Fact]
    public async Task Physical_vengeance_sends_acis_counter_system_messages()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(), expertisePenalty: false);
        var rec = kit.Record();
        var (_, attacker) = await kit.EnterAsync(classId: 0, race: 0, level: 40, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 0, race: 0, level: 1, x: PvpX + 40, y: PvpY, z: PvpZ);
        await EquipSwordAsync(kit, attacker);
        ApplyMirrorBuff(kit, defender, Counterattack, 1_700_000_000_000);
        attacker.KnownSkills[PowerStrike] = 4;
        attacker.MaxHp = attacker.CurHp = 50_000;
        attacker.MaxCp = attacker.CurCp = 0;
        attacker.MaxMp = 200;
        attacker.CurMp = 200;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, PowerStrike, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        Assert.NotNull(attacker.PendingHit);
        kit.World.ResolvePendingHitNow(attacker);

        Assert.Contains(defender.ObjectId,
            SystemMessageRecipients(rec, ZoneWorld.SysMsgCounteredAttack));
        Assert.Contains(attacker.ObjectId,
            SystemMessageRecipients(rec, ZoneWorld.SysMsgPerformingCounterattack));
    }

    [Fact]
    public async Task Debuff_reflect_succeed_notifies_caster_you_feel_effect()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var rec = kit.Record();
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        defender.TestCombatFuncs = [ReflectMagic100];
        attacker.KnownSkills[CurseWeakness] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, CurseWeakness, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Contains(attacker.ObjectId,
            SystemMessageRecipients(rec, ZoneWorld.SysMsgYouFeelSkillEffect));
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
        defender.MaxMp = 500;
        defender.CurMp = 500;
        var (castCost, burnPower) = ManaBurnReflectCosts(kit.World, attacker, kit.Game);
        int attackerMp = attacker.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(attacker.Session!, ManaBurn, defender.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Equal(attackerMp - castCost - burnPower, attacker.CurMp);
        Assert.NotEqual(Math.Max(1, kit.Game.Skills.Require(ManaBurn).LevelData(1).Power), burnPower);
        Assert.Equal(500, defender.CurMp);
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

        var tpl = kit.Game.Skills.Require(ManaBurn);
        tpl.TryLevelData(1, out var burnLv);
        int castCost = burnLv.MpConsume + burnLv.MpInitialConsume;
        int attackerMpBefore = attacker.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(attacker.Session!, ManaBurn, defender.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Equal(500, defender.CurMp);
        Assert.InRange(attacker.CurMp, attackerMpBefore - castCost, attackerMpBefore);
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
        defender.Player.MaxMp = 500;
        defender.Player.CurMp = 500;
        var (castCost, burnPower) = ManaBurnReflectCosts(bench.World, attacker.Player, bench.Game);
        int attackerMp = attacker.Player.CurMp;

        Assert.Null(await bench.World.TrySkillUseAsync(attacker.Session, ManaBurn, defender.Player.ObjectId,
            CancellationToken.None, ctrlPressed: true));
        await bench.World.CompleteCastNowAsync(attacker.Session);

        Assert.Equal(attackerMp - castCost - burnPower, attacker.Player.CurMp);
        Assert.Equal(500, defender.Player.CurMp);
    }

    [Fact]
    public async Task Area_debuff_three_victims_only_mirror_holder_reflects()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(), aoi: new SingleCellAoi(), expertisePenalty: false);
        var (_, caster) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, v1) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 30, y: PvpY, z: PvpZ);
        var (_, v2) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 20, y: PvpY, z: PvpZ);
        var (_, v3) = await kit.EnterAsync(classId: 10, race: 0, level: 80, x: PvpX + 40, y: PvpY, z: PvpZ);
        v1.PvpFlagged = v2.PvpFlagged = v3.PvpFlagged = true;
        v2.TestCombatFuncs = [ReflectMagic100];
        caster.KnownSkills[PoisonousCloud] = 1;
        caster.MaxMp = 500;
        caster.CurMp = 500;

        var affectIds = kit.World.HostileAffectTargetIds(caster, v1, PoisonousCloud);
        Assert.Contains(v2.ObjectId, affectIds);
        Assert.Contains(v3.ObjectId, affectIds);

        Assert.Null(await kit.World.TrySkillUseAsync(
            caster.Session!, PoisonousCloud, v1.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(caster.Session!);

        Assert.Contains(v1.Abnormals, a => a.Id == PoisonousCloud);
        Assert.Contains(v3.Abnormals, a => a.Id == PoisonousCloud);
        Assert.Contains(caster.Abnormals, a => a.Id == PoisonousCloud);
        Assert.DoesNotContain(v2.Abnormals, a => a.Id == PoisonousCloud);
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
    [InlineData(PhysicalMirror, ShieldBash, true)]
    [InlineData(Counterattack, PowerStrike, false)]
    public async Task Real_mirror_skills_use_catalog_percentages(int mirrorId, int incomingId, bool expectDebuffOnCaster)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(),
            expertisePenalty: incomingId is PowerStrike or ShieldBash ? false : TestHostDefaults.ProductionExpertisePenalty);
        int classId = incomingId switch
        {
            PowerStrike => 0,
            ShieldBash => Paladin,
            _ => 10,
        };
        int level = incomingId == PowerStrike ? 40 : 80;
        int defenderLevel = incomingId == PowerStrike ? 1 : level;
        int skillLevel = incomingId == PowerStrike ? 4 : 1;
        var (_, attacker) = await kit.EnterAsync(classId: classId, race: 0, level: level, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: classId, race: 0, level: defenderLevel, x: PvpX + 40, y: PvpY, z: PvpZ);
        if (incomingId is PowerStrike or ShieldBash)
        {
            await EquipSwordAsync(kit, attacker);
            await EquipShieldAsync(kit, attacker);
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
        {
            int debuffId = incomingId == ShieldBash ? ShieldBash : CurseWeakness;
            Assert.Contains(attacker.Abnormals, a => a.Id == debuffId);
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

    [Fact]
    public async Task Vengeance_kill_still_applies_damage_skill_debuff_on_defender()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(), expertisePenalty: false);
        var (_, attacker) = await kit.EnterAsync(classId: 36, race: 0, level: 40, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: 36, race: 0, level: 1, x: PvpX + 40, y: PvpY, z: PvpZ);
        await EquipDaggerAsync(kit, attacker);
        await EquipShieldAsync(kit, defender);
        ApplyMirrorBuff(kit, defender, Counterattack, 1_700_000_000_000);
        defender.PAtk = 500;
        attacker.KnownSkills[BlindingBlow] = 10;
        attacker.MaxHp = attacker.CurHp = 1;
        attacker.PDef = 1;
        attacker.MaxCp = attacker.CurCp = 0;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, BlindingBlow, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        Assert.NotNull(attacker.PendingHit);
        kit.World.ResolvePendingHitNow(attacker);

        Assert.True(attacker.Dead || attacker.CurHp <= 0);
        Assert.Contains(defender.Abnormals, a => a.Id == BlindingBlow);
    }

    [Fact]
    public void Reflected_damage_skill_debuff_lands_without_skill_roll_when_per_effect_has_no_power()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: new AlwaysFailLandCombatRandom()));
        var attacker = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MAtk = 200,
            X = 1,
            Y = 1,
            Z = 0,
        };
        var defender = new ZoneEntity { ObjectId = 2, Kind = ZoneEntityKind.Player, Level = 80, MDef = 100, X = 2, Y = 1, Z = 0 };
        var tpl = game.Skills.Require(AuraFlare);
        tpl.TryLevelData(1, out var lv);
        Assert.True(world.TestRollDebuffLand(attacker, defender, tpl, lv, out _, testRng: new AlwaysFailLandCombatRandom(),
            acisReflectedDamageEffects: true));
    }

    [Fact]
    public async Task Summon_vengeance_vs_mirrored_player_flags_owner_and_damages_summon()
    {
        const int hatchCollar = 3500;
        const int wildStunAction = 1003;
        const int gremlin = 20_001;
        const int x = 46_045, y = 41_251, z = -3440;
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(LoadTestCombatSettings.Disabled, clock: () => clock.Now,
            combatRandom: new AlwaysLandCombatRandom());
        var owner = await bench.EnterAsync("sumven", "SumVen",
            [new StoredItem(57, 1000, -1), new StoredItem(hatchCollar, 1, -1)], level: 20, x: x, y: y, z: z);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session,
            owner.Inventory.Items.Single(i => i.ItemId == hatchCollar).ObjectId, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var hatch = bench.World.SummonOfOnStep(owner.Player)!;
        hatch.MaxHp = hatch.CurHp = 8000;
        hatch.PDef = 1;
        hatch.CurMp = hatch.MaxMp;
        hatch.Summon!.Pet!.Fed = 999;
        var prey = bench.World.SpawnMonsterAt(gremlin, x + 35, y, z)!;
        prey.MaxHp = prey.CurHp = 50_000;
        prey.PAtk = 500;
        prey.TestCombatFuncs = [new SkillStatFunc(CombatStat.VengeancePdam, 'a', [100])];
        owner.Session.SelectedTargetId = prey.ObjectId;
        int hatchHp = hatch.CurHp;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, wildStunAction, ctrl: false, shift: false,
            CancellationToken.None));
        Assert.Equal(4710, hatch.Summon!.PendingSkillId);
        hatch.Summon.Pet!.Fed = 999;
        long Now() => clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < 250; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(CancellationToken.None);
            if (hatch.Summon!.PendingSkillId == 0 && hatch.CastingUntilMs <= Now() && hatch.PendingHit == null)
                break;
        }

        Assert.True(prey.CurHp < 50_000);
        Assert.True(hatch.CurHp < hatchHp, "vengeance should damage the summon");
        // Owner purple flag on playable targets: NetSummonActionUseTests.Debuff_special_on_player_sets_owner_pvp_flag.
    }

    [Fact]
    public async Task Charge_dam_vengeance_hits_caster_and_defender_with_skill_damage()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: PhysicalHitThenReflectRandom, expertisePenalty: false);
        var (_, attacker) = await kit.EnterAsync(classId: Gladiator, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        var (_, defender) = await kit.EnterAsync(classId: Gladiator, race: 0, level: 1, x: PvpX + 40, y: PvpY, z: PvpZ);
        await EquipDualSwordsAsync(kit, attacker);
        await EquipDualSwordsAsync(kit, defender);
        defender.TestCombatFuncs = [new SkillStatFunc(CombatStat.VengeancePdam, 'a', [100])];
        var chargeTpl = kit.Game.Skills.Require(DoubleSonicSlash);
        Assert.Equal(40, chargeTpl.AcisCastRange);
        Assert.True(ZoneCombat.SkillReflectHasVengeance(
            kit.World.TestRollAcisSkillReflect(defender, chargeTpl, new AlwaysLandCombatRandom())));
        attacker.ForceCharges = 3;
        attacker.KnownSkills[DoubleSonicSlash] = 31;
        attacker.MaxHp = attacker.CurHp = 50_000;
        attacker.MaxMp = attacker.CurMp = 2000;
        attacker.MaxCp = attacker.CurCp = 0;
        int defenderHp = defender.CurHp;
        int attackerHp = attacker.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, DoubleSonicSlash, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        Assert.NotNull(attacker.PendingHit);
        kit.World.ResolvePendingHitNow(attacker);

        Assert.True(defender.CurHp < defenderHp);
        Assert.True(attacker.CurHp < attackerHp);
    }

    [Fact]
    public async Task Mirror_buff_stats_match_acis_xml_and_reflect_thresholds()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        long now = 1_700_000_000_000;
        var (_, bearer) = await kit.EnterAsync(classId: Paladin, race: 0, level: 80, x: PvpX, y: PvpY, z: PvpZ);
        await EquipShieldAsync(kit, bearer);
        ApplyMirrorBuff(kit, bearer, PhysicalMirror, now);
        Assert.Equal(30, StatPct(kit.World, bearer, CombatStat.ReflectSkillPhysic));
        Assert.Equal(10, StatPct(kit.World, bearer, CombatStat.ReflectSkillMagic));
        var physSkill = kit.Game.Skills.Require(PowerStrike);
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            kit.World.TestRollAcisSkillReflect(bearer, physSkill, new ScriptedCombatRandom(29)));
        Assert.NotEqual(ZoneCombat.AcisSkillReflect.Succeed,
            kit.World.TestRollAcisSkillReflect(bearer, physSkill, new ScriptedCombatRandom(30)));

        bearer.Abnormals.Clear();
        ApplyMirrorBuff(kit, bearer, MagicalMirror, now);
        Assert.Equal(10, StatPct(kit.World, bearer, CombatStat.ReflectSkillPhysic));
        Assert.Equal(30, StatPct(kit.World, bearer, CombatStat.ReflectSkillMagic));

        bearer.Abnormals.Clear();
        ApplyMirrorBuff(kit, bearer, ShieldOfRevenge, now);
        Assert.Equal(40, StatPct(kit.World, bearer, CombatStat.VengeancePdam));

        bearer.Abnormals.Clear();
        ApplyMirrorBuff(kit, bearer, Counterattack, now);
        Assert.Equal(100, StatPct(kit.World, bearer, CombatStat.VengeancePdam));
    }

    sealed class AlwaysFailLandCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue <= 0 ? 0 : maxValue - 1;
        public override int Next(int minValue, int maxValue) => maxValue - 1;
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