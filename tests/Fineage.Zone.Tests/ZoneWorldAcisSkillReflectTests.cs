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

    static SkillStatFunc ReflectMagic100 => new(CombatStat.ReflectSkillMagic, 'a', [100]);
    static SkillStatFunc VengeanceMagic100 => new(CombatStat.VengeanceMdam, 'a', [100]);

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
}