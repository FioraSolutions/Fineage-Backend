using Fineage.Zone.World;

namespace Fineage.Zone.Combat;

/// <summary>
/// Mobius <c>ImmobileBuff</c> / <c>ImmobilePetBuff</c>: movement is disabled while the abnormal is live.
/// Scope follows Mobius <c>EffectScope</c> — <c>SELF</c> rows (Vengeance 368) immobilize only the effector,
/// not debuff victims that carry the same skill id.
/// </summary>
internal static class ImmobileEffectRules
{
    public const string ImmobileBuff = "ImmobileBuff";
    public const string ImmobilePetBuff = "ImmobilePetBuff";

    static readonly SkillEffectCatalog DefaultCatalog = SkillEffectCatalog.LoadDefault();

    public static bool IsBuffImmobilized(ZoneEntity entity) =>
        IsBuffImmobilized(entity, DefaultCatalog);

    public static bool IsBuffImmobilized(ZoneEntity entity, SkillEffectCatalog catalog)
    {
        foreach (var ab in entity.Abnormals)
        {
            if (!catalog.TryGet(ab.Id, out var rows))
                continue;
            foreach (var row in rows)
            {
                if (row.Name.Equals(ImmobilePetBuff, StringComparison.OrdinalIgnoreCase))
                {
                    if (entity.Summon != null && ImmobileRowAppliesToBearer(row, ab, entity))
                        return true;
                    continue;
                }
                if (row.Name.Equals(ImmobileBuff, StringComparison.OrdinalIgnoreCase) &&
                    ImmobileRowAppliesToBearer(row, ab, entity))
                    return true;
            }
        }
        return false;
    }

    static bool ImmobileRowAppliesToBearer(
        SkillEffectCatalog.Effect row,
        ZoneAbnormalEntry ab,
        ZoneEntity entity)
    {
        if (!row.IsSelfScope)
            return true;
        return ab.EffectorObjectId == entity.ObjectId;
    }
}