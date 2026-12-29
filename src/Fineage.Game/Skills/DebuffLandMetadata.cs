namespace Fineage.Game.Skills;

/// <summary>Mobius CT0 Interlude debuff land-rate rows in <c>skills.json</c> (calcEffectSuccess inputs).</summary>
public static class DebuffLandMetadata
{
    /// <summary>Mobius <c>activateRate == -1</c> or <c>basicProperty == NONE</c>: land without rolling.</summary>
    public static bool IsGuaranteedLand(int activateRate) => activateRate < 0;

    /// <summary>Mobius skips calcEffectSuccess when basicProperty is omitted or NONE.</summary>
    public static bool IsGuaranteedByBasicProperty(string? basicProperty)
    {
        string bp = (basicProperty ?? "").Trim().ToUpperInvariant();
        return bp.Length == 0 || bp == "NONE";
    }

    /// <summary>
    /// Returns null when valid. Pinned <paramref name="activateRate"/> &lt; 0 skips the stat roll (guaranteed).
    /// </summary>
    public static string? ValidateLandRateFields(SkillDefinition skill)
    {
        if (!skill.IsDebuff || IsGuaranteedLand(skill.ActivateRate))
            return null;
        if (string.IsNullOrWhiteSpace(skill.BasicProperty) || IsGuaranteedByBasicProperty(skill.BasicProperty))
            return $"skill {skill.SkillId} debuff missing basicProperty";
        for (int level = 1; level <= skill.MaxLevel; level++)
        {
            int rate = skill.ActivateRateAt(level);
            if (IsGuaranteedLand(rate))
                return $"skill {skill.SkillId} level {level} activateRate must not be negative on a rolling debuff";
            if (rate == 0)
                return $"skill {skill.SkillId} level {level} activateRate=0 is invalid (use -1 for guaranteed land)";
            if (skill.LevelData(level).MagicLevel <= 0)
                return $"skill {skill.SkillId} level {level} missing magicLevel for debuff land";
        }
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