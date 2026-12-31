using Fineage.Game;
using Fineage.Game.Skills;

namespace Fineage.Zone.Tests;

/// <summary>
/// Area skills 4146 / 4148 are not player-skill rows in <c>data/skills.json</c>; zone tests inject minimal
/// templates aligned with pinned aCis levels used by <c>godad_swamp_pc*</c> (4148-7, 4146-3).
/// </summary>
internal static class GodadSwampPcTestSkills
{
    static SkillLevelData Lv(int level, int abnormalLevel = 1, int magicLevel = 1) => new(level, 0, 10, abnormalLevel, magicLevel)
    {
        HitTimeMs = 0,
        CoolTimeMs = 0,
    };

    static SkillDefinition Poison4148() =>
        new(4148, "Poison", passive: false, operateType: "A1", targetType: "ONE", castRange: 0, reuseDelayMs: 0,
            abnormalTimeSeconds: 5, isDebuff: true,
            levels:
            [
                Lv(1, 2, 10), Lv(2, 3, 20), Lv(3, 4, 30), Lv(4, 5, 40), Lv(5, 6, 50), Lv(6, 7, 60), Lv(7, 8, 70),
            ])
        {
            AbnormalType = "poison",
            ActivateRate = -1,
            AcisSkillType = "POISON",
        };

    static SkillDefinition PdefDown4146() =>
        new(4146, "Decrease P.Def", passive: false, operateType: "A1", targetType: "ONE", castRange: 0, reuseDelayMs: 0,
            abnormalTimeSeconds: 5, isDebuff: true, levels: [Lv(1, 1, 1), Lv(2, 2, 1), Lv(3, 3, 1)])
        {
            AbnormalType = "pd_down",
            ActivateRate = -1,
            AcisSkillType = "DEBUFF",
        };

    public static GameData GameWithGodadAreaSkills() => GameData.From(
        TestCatalogs.Game.Items,
        TestCatalogs.Game.StarterKits,
        skills: SkillCatalog.WithOverrides(TestCatalogs.Game.Skills, Poison4148(), PdefDown4146()));
}