using Fineage.Game.Skills;

namespace Fineage.Zone.Tests.Support;

static class SkillDefinitionTestClones
{
    public static SkillDefinition Clone(SkillDefinition skill) =>
        Clone(skill, activateRate: skill.ActivateRate, basicProperty: skill.BasicProperty, levels: null);

    public static SkillDefinition Clone(
        SkillDefinition skill,
        int activateRate,
        string? basicProperty,
        SkillLevelData[]? levels = null)
    {
        levels ??= CopyLevels(skill);
        if (levels.Length > 0 && basicProperty is null)
        {
            // allow explicit empty string below
        }

        return new SkillDefinition(
            skill.SkillId,
            skill.Name,
            skill.Passive,
            skill.OperateType,
            skill.TargetType,
            skill.CastRange,
            skill.ReuseDelayMs,
            skill.AbnormalTimeSeconds,
            skill.IsDebuff,
            levels)
        {
            AbnormalType = skill.AbnormalType,
            MagicType = skill.MagicType,
            EffectRange = skill.EffectRange,
            AffectRange = skill.AffectRange,
            AffectRangeLevels = skill.AffectRangeLevels,
            AbnormalVisualEffect = skill.AbnormalVisualEffect,
            Trait = skill.Trait,
            ActivateRate = activateRate,
            LvlBonusRate = skill.LvlBonusRate,
            BasicProperty = basicProperty ?? skill.BasicProperty,
            EffectPoints = skill.EffectPoints,
            UsingKinds = skill.UsingKinds,
            CastConditionBlocks = skill.CastConditionBlocks.ToArray(),
            PlayerConditions = skill.PlayerConditions,
            ChannelingTickMs = skill.ChannelingTickMs,
            MpPerChanneling = skill.MpPerChanneling,
            ChannelingSkillId = skill.ChannelingSkillId,
            CanBeDispeled = skill.CanBeDispeled,
        };
    }

    public static SkillLevelData[] CopyLevels(SkillDefinition skill)
    {
        var levels = new SkillLevelData[skill.MaxLevel];
        for (int i = 0; i < levels.Length; i++)
            levels[i] = skill.LevelData(i + 1);
        return levels;
    }
}