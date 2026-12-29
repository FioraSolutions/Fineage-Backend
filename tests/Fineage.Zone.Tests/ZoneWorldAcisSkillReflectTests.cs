using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>PR B #1536: world skill paths wire <c>CalcSkillReflect</c> like aCis handlers.</summary>
public sealed class ZoneWorldAcisSkillReflectTests
{
    const int WindStrike = 1177;
    const int CurseDiscord = 1163;
    const int PhysicalMirror = 350;
    const int MagicalMirror = 351;
    const int ShieldOfRevenge = 439;
    const int Counterattack = 447;
    const int ManaBurn = 1398;
    const int PowerStrike = 3;

    static SkillStatFunc ReflectMagic100 => new(CombatStat.ReflectSkillMagic, 'a', [100]);
    static SkillStatFunc VengeanceMagic100 => new(CombatStat.VengeanceMdam, 'a', [100]);
    static SkillStatFunc ReflectPhysic100 => new(CombatStat.ReflectSkillPhysic, 'a', [100]);
    static SkillStatFunc VengeancePdam100 => new(CombatStat.VengeancePdam, 'a', [100]);

    [Fact]
    public async Task Continuous_debuff_reflect_succeed_lands_on_caster_not_target()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: 49_040, y: 50_000, z: -3000);
        defender.TestCombatFuncs = [ReflectMagic100];
        attacker.KnownSkills[CurseDiscord] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, CurseDiscord, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Contains(attacker.Abnormals, a => a.Id == CurseDiscord);
        Assert.DoesNotContain(defender.Abnormals, a => a.Id == CurseDiscord);
    }

    [Fact]
    public async Task Magic_vengeance_redirects_skill_damage_to_caster()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: 49_040, y: 50_000, z: -3000);
        defender.TestCombatFuncs = [VengeanceMagic100];
        attacker.KnownSkills[WindStrike] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        int defenderHp = defender.CurHp;
        int attackerHp = attacker.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, WindStrike, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Equal(defenderHp, defender.CurHp);
        Assert.True(attacker.CurHp < attackerHp);
    }


    [Fact]
    public async Task Magic_vengeance_kill_does_not_give_defender_pk_karma()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: 49_040, y: 50_000, z: -3000);
        defender.TestCombatFuncs = [VengeanceMagic100];
        attacker.KnownSkills[WindStrike] = 1;
        attacker.CurHp = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, WindStrike, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.True(attacker.Dead);
        Assert.False(defender.PvpFlagged);
        Assert.Equal(0, defender.Karma);
        Assert.Equal(0, defender.PkKills);
    }

    [Fact]
    public void Hero_debuff_canBeReflected_false_never_reflects()
    {
        var game = GameData.LoadDefault();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            game: game,
            combatRandom: new Random(1)));
        var defender = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            X = 100,
            Y = 100,
        };
        defender.TestCombatFuncs = [ReflectMagic100];
        world.PlaceEntity(defender);
        var heroDebuff = game.Skills.Require(1375);
        var reflect = world.TestRollAcisSkillReflect(
            defender, heroDebuff, new AcisDebuffLandRollTests.ScriptedRandom(0));
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed, reflect);
    }

    [Fact]
    public void Physical_vengeance_counter_is_plain_damage_without_absorb()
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
        var defender = new ZoneEntity
        {
            ObjectId = 2,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MaxHp = 5000,
            CurHp = 5000,
            PAtk = 1000,
            X = 100,
            Y = 100,
        };
        var caster = new ZoneEntity
        {
            ObjectId = 3,
            Kind = ZoneEntityKind.Player,
            Level = 80,
            MaxHp = 5000,
            CurHp = 5000,
            PDef = 500,
            MaxMp = 500,
            CurMp = 100,
            X = 110,
            Y = 100,
        };
        caster.TestCombatFuncs = [new SkillStatFunc(CombatStat.AbsorbDam, 'a', [100])];
        world.PlaceEntity(defender);
        world.PlaceEntity(caster);
        int counter = ZoneCombat.AcisVengeanceCounterDamage(1000, 500);
        Assert.Equal(1400, counter);
        int casterHp = caster.CurHp;
        int casterMp = caster.CurMp;
        world.TestApplyAcisSkillVengeanceDamage(defender, caster, counter, skillId: 3, now);
        Assert.Equal(casterHp - counter, caster.CurHp);
        Assert.Equal(casterMp, caster.CurMp);
    }

    [Fact]
    public async Task Reflected_debuff_that_resists_leaves_existing_debuff_on_caster()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new ScriptedCombatRandom(100, 100));
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: 49_040, y: 50_000, z: -3000);
        defender.TestCombatFuncs = [ReflectMagic100];
        attacker.KnownSkills[CurseDiscord] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        long now = 1_700_000_000_000;
        var template = kit.Game.Skills.Require(CurseDiscord);
        template.TryLevelData(1, out var levelData);
        Assert.True(kit.World.TestApplyAbnormalFromSkill(template, levelData, attacker, now, attacker));
        Assert.Contains(attacker.Abnormals, a => a.Id == CurseDiscord);

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, CurseDiscord, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.Contains(attacker.Abnormals, a => a.Id == CurseDiscord);
        Assert.DoesNotContain(defender.Abnormals, a => a.Id == CurseDiscord);
    }


    public static TheoryData<int, int, int> MirrorBuffRows { get; } = new()
    {
        { PhysicalMirror, (int)CombatStat.ReflectSkillPhysic, CurseDiscord },
        { MagicalMirror, (int)CombatStat.ReflectSkillMagic, CurseDiscord },
        { ShieldOfRevenge, (int)CombatStat.VengeanceMdam, WindStrike },
        { Counterattack, (int)CombatStat.VengeanceMdam, WindStrike },
    };

    [Theory]
    [MemberData(nameof(MirrorBuffRows))]
    public async Task Mirror_buffs_350_351_439_447_stats_drive_reflect(int mirrorSkillId, int stat, int incomingId)
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (_, attacker) = await kit.EnterAsync(classId: 10, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, defender) = await kit.EnterAsync(classId: 10, race: 0, x: 49_040, y: 50_000, z: -3000);
        long now = 1_700_000_000_000;
        var mirror = kit.Game.Skills.Require(mirrorSkillId);
        mirror.TryLevelData(1, out var mirrorLv);
        Assert.True(kit.World.TestApplyAbnormalFromSkill(mirror, mirrorLv, defender, now, defender));
        defender.TestCombatFuncs = [new SkillStatFunc((CombatStat)stat, 'a', [100])];

        attacker.KnownSkills[incomingId] = 1;
        attacker.MaxMp = 500;
        attacker.CurMp = 500;
        int attackerHp = attacker.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(
            attacker.Session!, incomingId, defender.ObjectId, CancellationToken.None, ctrlPressed: true));
        await kit.World.CompleteCastNowAsync(attacker.Session!);

        Assert.NotEqual(defender.ObjectId, attacker.ObjectId);
        bool reflected = incomingId == CurseDiscord
            ? attacker.Abnormals.Any(a => a.Id == CurseDiscord)
            : attacker.CurHp < attackerHp;
        Assert.True(reflected);
    }

    /// <summary>First roll 0 → reflect/vengeance; second roll 100 → resist land.</summary>
    sealed class ScriptedCombatRandom(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxValue) => maxValue <= 0 ? 0 : Next(0, maxValue);
        public override int Next(int minValue, int maxValue)
        {
            int v = _i < values.Length ? values[_i++] : 0;
            return Math.Clamp(minValue + v, minValue, maxValue - 1);
        }
    }
}