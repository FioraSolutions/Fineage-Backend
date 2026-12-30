namespace Fineage.Game.Skills;

/// <summary>aCis 382 <c>Formulas.calcSkillReflect</c> catalog guards (PR A #1536).</summary>
public static class AcisSkillReflectMetadata
{
    public static string? Validate(SkillDefinition skill)
    {
        if (string.IsNullOrWhiteSpace(skill.AcisSkillType))
            return $"skill {skill.SkillId} ({skill.Name}) missing acisSkillType in {SkillCatalog.FileName}";
        return null;
    }

    public static IReadOnlyList<string> CollectValidationErrors(IEnumerable<SkillDefinition> skills) =>
        skills
            .Select(Validate)
            .Where(err => err != null)
            .Cast<string>()
            .ToList();

    public static IReadOnlyList<string> CollectValidationErrors(SkillCatalog catalog) =>
        CollectValidationErrors(catalog.Skills);
}