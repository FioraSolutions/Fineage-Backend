namespace Fineage.Game.Skills;

/// <summary>Load-time checks for aCis <c>DRAIN</c> <c>absorbPart</c> / <c>absorbAbs</c> on catalog skills.</summary>
public static class AcisDrainMetadata
{
    public static List<string> CollectValidationErrors(IReadOnlyList<SkillDefinition> skills)
    {
        var errors = new List<string>();
        foreach (var skill in skills)
        {
            if (!skill.IsAcisDrain)
                continue;
            for (int level = 1; level <= skill.MaxLevel; level++)
            {
                if (!skill.TryLevelData(level, out var row))
                {
                    errors.Add($"skill {skill.SkillId} ({skill.Name}) missing level {level} row");
                    continue;
                }
                if (!row.AbsorbPart.HasValue)
                    errors.Add($"skill {skill.SkillId} ({skill.Name}) level {level} missing absorbPart in {SkillCatalog.FileName}");
            }
        }
        return errors;
    }
}