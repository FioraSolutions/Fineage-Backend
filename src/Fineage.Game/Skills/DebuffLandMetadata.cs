namespace Fineage.Game.Skills;

/// <summary>Mobius CT0 Interlude debuff land-rate rows in <c>skills.json</c> (calcEffectSuccess inputs).</summary>
public static class DebuffLandMetadata
{
    /// <summary>Mobius <c>activateRate == -1</c> or <c>basicProperty == NONE</c>: land without rolling.</summary>
    public static bool IsGuaranteedLand(int activateRate) => activateRate < 0;

    /// <summary>
    /// Returns null when valid. Debuffs with <paramref name="activateRate"/> &lt; 0 skip the stat roll (guaranteed).
    /// </summary>
    public static string? ValidateLandRateFields(
        int skillId,
        bool isDebuff,
        int activateRate,
        string? basicProperty,
        int maxLevel,
        Func<int, SkillLevelData> levelData)
    {
        if (!isDebuff || IsGuaranteedLand(activateRate))
            return null;
        if (activateRate == 0)
            return $"skill {skillId} debuff activateRate=0 is invalid (use -1 for guaranteed land)";
        if (string.IsNullOrWhiteSpace(basicProperty))
            return $"skill {skillId} debuff missing basicProperty";
        for (int level = 1; level <= maxLevel; level++)
        {
            if (levelData(level).MagicLevel <= 0)
                return $"skill {skillId} level {level} missing magicLevel for debuff land";
        }
        return null;
    }

    /// <summary>Every rolling debuff in the catalog must pass <see cref="ValidateLandRateFields"/>.</summary>
    public static IReadOnlyList<string> CollectValidationErrors(SkillCatalog catalog)
    {
        var errors = new List<string>();
        foreach (var skill in catalog.Skills)
        {
            string? err = ValidateLandRateFields(
                skill.SkillId,
                skill.IsDebuff,
                skill.ActivateRate,
                skill.BasicProperty,
                skill.MaxLevel,
                skill.LevelData);
            if (err != null)
                errors.Add(err);
        }
        return errors;
    }
}