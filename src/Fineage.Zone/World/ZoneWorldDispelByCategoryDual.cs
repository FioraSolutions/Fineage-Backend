using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

/// <summary>
/// Skills with both <c>DispelByCategory</c> buff + debuff rows (e.g. NPC 7003): hostile cancel vs friendly cleanse
/// cast setup; every row is applied on hit via <see cref="ZoneWorld.ApplyDispelByCategoryForSkill"/>.
/// </summary>
public sealed partial class ZoneWorld
{
    string? TrySkillUseDispelByCategoryDual(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        IReadOnlyList<SkillEffectCatalog.Effect> rows)
    {
        var buff = rows.First(r => string.Equals(r.Slot, "buff", StringComparison.OrdinalIgnoreCase));
        var debuff = rows.First(r => string.Equals(r.Slot, "debuff", StringComparison.OrdinalIgnoreCase));

        if (template.EffectPointAt(level) >= 0)
            return TrySkillUseDispelByCategoryFriendly(session, player, request, template, levelData, level, now, debuff);
        return TrySkillUseCancel(session, player, request, template, levelData, level, now, buff);
    }
}