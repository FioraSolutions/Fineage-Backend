namespace Fineage.Game.Skills;

/// <summary>Load-time checks: rows in <see cref="SkillMdotCatalog"/> match skills.json land templates.</summary>
public static class AcisSkillMdotMetadata
{
    public static List<string> CollectValidationErrors(IReadOnlyList<SkillDefinition> skills, SkillMdotCatalog mdots)
    {
        var errors = new List<string>();
        foreach (var skill in skills)
            errors.AddRange(Validate(skill, mdots));
        return errors;
    }

    public static IReadOnlyList<string> Validate(SkillDefinition skill, SkillMdotCatalog mdots)
    {
        var errors = new List<string>();
        if (!mdots.TryGet(skill.SkillId, out var mdot))
            return errors;

        if (!skill.TryLevelData(1, out _))
            return errors;

        if (mdot.Infinite)
        {
            if (!SkillPersistRules.IsToggle(skill))
            {
                errors.Add(
                    $"skill {skill.SkillId} ({skill.Name}) in {SkillMdotCatalog.FileName} is infinite mdot but is not operateType T in {SkillCatalog.FileName}");
                return errors;
            }

            for (int level = 1; level <= skill.MaxLevel; level++)
            {
                if (mdot.MpAt(level) <= 0)
                    errors.Add(
                        $"skill {skill.SkillId} ({skill.Name}) level {level} invalid mdot mp in {SkillMdotCatalog.FileName}");
            }

            return errors;
        }

        if (!skill.IsDebuff || !skill.LandEffectTemplates.Any(t =>
                string.Equals(t.Name, "ManaDamOverTime", StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(
                $"skill {skill.SkillId} ({skill.Name}) in {SkillMdotCatalog.FileName} missing ManaDamOverTime landEffectTemplates in {SkillCatalog.FileName}");
            return errors;
        }

        for (int level = 1; level <= skill.MaxLevel; level++)
        {
            if (mdot.TickCountAt(level) <= 0 || mdot.MpAt(level) <= 0)
                errors.Add(
                    $"skill {skill.SkillId} ({skill.Name}) level {level} invalid mdot count/mp in {SkillMdotCatalog.FileName}");
        }

        return errors;
    }
}