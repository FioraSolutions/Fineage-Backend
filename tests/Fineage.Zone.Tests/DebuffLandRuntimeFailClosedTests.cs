using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Npcs;
using Fineage.Zone.Tests.Support;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Runtime fail-closed: invalid land-rate rows never land, even when combat RNG always favors success.
/// </summary>
public sealed class DebuffLandRuntimeFailClosedTests
{
    const int ProbeSkillId = 4038;

    [Theory]
    [InlineData("", 80)]
    [InlineData("MEN", 0)]
    [InlineData("MEN", 80, 0)]
    public async Task Invalid_land_metadata_never_applies_abnormal(string basicProperty, int activateRate, int magicLevel = 10)
    {
        var template = TestCatalogs.Game.Skills.Require(ProbeSkillId);
        var levels = SkillDefinitionTestClones.CopyLevels(template);
        var lv0 = levels[0];
        levels[0] = new SkillLevelData(
            lv0.Level,
            lv0.MpConsume,
            lv0.Power,
            lv0.AbnormalLevel,
            magicLevel,
            lv0.MpInitialConsume)
        {
            HitTimeMs = lv0.HitTimeMs,
            CoolTimeMs = lv0.CoolTimeMs,
        };
        var broken = SkillDefinitionTestClones.Clone(template, activateRate, basicProperty, levels);
        var game = GameData.From(
            TestCatalogs.Game.Items,
            TestCatalogs.Game.StarterKits,
            skills: SkillCatalog.WithOverrides(TestCatalogs.Game.Skills, broken));

        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(),
            "elven_starting",
            combatRandom: new AlwaysLandCombatRandom(),
            game: game);
        var mob = kit.World.FirstAttackableNpc()!;
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0, x: mob.X + 10, y: mob.Y, z: mob.Z);

        var skill = new NpcAiSupportSkill(ProbeSkillId, 1, ReuseDelayMs: 8000, Mp: 13, MpInitial: 0,
            AbnormalTimeSeconds: 30, AbnormalLevel: 1, Slot: "ATTACK_TIME_UP");
        mob.CurMp = mob.MaxMp;

        Assert.True(kit.World.CastNpcSupport(mob, player, skill, "debuff"));
        kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + 10_000);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == ProbeSkillId);
    }
}