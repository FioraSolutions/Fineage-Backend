namespace Fineage.Game.Skills;

/// <summary>aCis Interlude C6 debuff land-rate catalog guards (PR B2).</summary>
public static class DebuffLandMetadata
{
    /// <summary>Mobius <c>activateRate == -1</c> without aCis rolling override → guaranteed land.</summary>
    public static bool IsGuaranteedLand(int activateRate) => activateRate < 0;

    /// <summary>Mobius skips rolling when basicProperty is omitted or NONE (legacy catalog rows).</summary>
    public static bool IsGuaranteedByBasicProperty(string? basicProperty)
    {
        string bp = (basicProperty ?? "").Trim().ToUpperInvariant();
        return bp.Length == 0 || bp == "NONE";
    }

    /// <summary>Returns null when valid for aCis rolling debuffs.</summary>
    public static string? ValidateLandRateFields(SkillDefinition skill)
    {
        if (!skill.IsDebuff || AcisDebuffLandPath.IsGuaranteed(skill))
            return null;

        if (AcisDebuffLandPath.UsesPerEffectLand(skill))
        {
            bool any = false;
            foreach (var tpl in skill.LandEffectTemplates)
            {
                if (tpl.ResolvedEffectPower is not > 0 && string.IsNullOrWhiteSpace(tpl.ResolvedEffectType))
                    continue;
                if (tpl.ResolvedEffectPower is not > 0 || string.IsNullOrWhiteSpace(tpl.ResolvedEffectType))
                    return $"skill {skill.SkillId} per-effect debuff has incomplete landEffectTemplates row";
                any = true;
            }
            if (!any)
                return $"skill {skill.SkillId} per-effect debuff missing resolved effect rows";
            if (AcisDebuffLandCatalog.RollsSkillSuccess(skill))
            {
                if (skill.EffectPowerAt(1) <= 0)
                    return $"skill {skill.SkillId} debuff missing effectPower for calcSkillSuccess";
                if (string.IsNullOrWhiteSpace(skill.EffectType))
                    return $"skill {skill.SkillId} debuff missing effectType for calcSkillSuccess";
                if (!skill.LevelDependImported)
                    return $"skill {skill.SkillId} debuff missing levelDepend for calcSkillSuccess";
            }
        }
        else if (AcisDebuffLandPath.UsesSkillLevelLand(skill) || AcisDebuffLandPath.RollsDespiteMinusOneActivateRate(skill))
        {
            if (skill.EffectPowerAt(1) <= 0)
                return $"skill {skill.SkillId} debuff missing effectPower for calcSkillSuccess";
            if (string.IsNullOrWhiteSpace(skill.EffectType))
                return $"skill {skill.SkillId} debuff missing effectType for calcSkillSuccess";
            if (!skill.LevelDependImported)
                return $"skill {skill.SkillId} debuff missing levelDepend for calcSkillSuccess";
        }
        else
            return $"skill {skill.SkillId} debuff has no aCis land path";

        return null;
    }

    /// <summary>Every rolling debuff in the catalog must pass <see cref="ValidateLandRateFields"/>.</summary>
    public static IReadOnlyList<string> CollectValidationErrors(SkillCatalog catalog) =>
        catalog.Skills
            .Select(ValidateLandRateFields)
            .Where(err => err != null)
            .Cast<string>()
            .ToList();
}