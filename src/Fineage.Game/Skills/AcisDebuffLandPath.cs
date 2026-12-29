namespace Fineage.Game.Skills;

/// <summary>
/// Which pinned aCis <c>Formulas</c> land-rate path applies for a debuff skill row (PR B2).
/// </summary>
public static class AcisDebuffLandPath
{
    /// <summary>
    /// Per-effect <c>calcEffectSuccess</c> when a template row carries resolved power/type (e.g. Blizzard 1290 MDAM+debuff).
    /// </summary>
    public static bool UsesPerEffectLand(SkillDefinition skill) =>
        skill.LandEffectTemplates.Any(t =>
            t.ResolvedEffectPower is > 0 && !string.IsNullOrWhiteSpace(t.ResolvedEffectType));

    /// <summary>
    /// First debuff land template for <see cref="UsesPerEffectLand"/> skills.
    /// </summary>
    public static AcisLandEffectTemplate? PrimaryLandTemplate(SkillDefinition skill)
    {
        foreach (var t in skill.LandEffectTemplates)
        {
            if (t.ResolvedEffectPower is > 0 && !string.IsNullOrWhiteSpace(t.ResolvedEffectType))
                return t;
        }
        return null;
    }

    /// <summary>
    /// Fineage applies one abnormal per skill: when several effect templates roll, only the row matching
    /// <see cref="SkillDefinition.EffectType"/> (the applied abnormal) may decide the land result.
    /// </summary>
    public static bool LandEffectDecidesApply(SkillDefinition skill, string resolvedEffectType)
    {
        int rolling = 0;
        foreach (var t in skill.LandEffectTemplates)
        {
            if (t.ResolvedEffectPower is > 0 && !string.IsNullOrWhiteSpace(t.ResolvedEffectType))
                rolling++;
        }
        if (rolling <= 1 || string.IsNullOrWhiteSpace(skill.EffectType))
            return true;
        return string.Equals(resolvedEffectType, skill.EffectType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>activateRate &lt; 0</c> Mobius guaranteed rows that aCis still rolls (audit migrate_to_rolling_in_pr_b2).
    /// </summary>
    public static bool RollsDespiteMinusOneActivateRate(SkillDefinition skill) =>
        skill.IsDebuff
        && skill.ActivateRate < 0
        && skill.EffectPowerAt(1) > 0
        && !string.IsNullOrWhiteSpace(skill.EffectType)
        && skill.LevelDependImported;

    /// <summary>Skill-level <c>calcSkillSuccess</c> when not per-effect and not guaranteed.</summary>
    public static bool UsesSkillLevelLand(SkillDefinition skill) =>
        skill.IsDebuff
        && !IsGuaranteed(skill)
        && !UsesPerEffectLand(skill);

    public static bool IsGuaranteed(SkillDefinition skill) =>
        DebuffLandMetadata.IsGuaranteedLand(skill.ActivateRate) && !RollsDespiteMinusOneActivateRate(skill);
}