using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>TARGET_AREA_CORPSE_MOB</c> with <c>L2SkillType.SWEEP</c> (Festive Sweeper 444): spoiled dead
/// <c>Attackable</c> corpses within <c>skillRadius</c> / affectRange around the selected primary corpse.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Mobius / aCis sweep AoE: primary corpse at center, radius from <see cref="ResolveAffectRange"/>,
    /// spoiler is caster or same party (683), spoiled (343), not too old (1247).
    /// </summary>
    List<ZoneEntity> CorpseAffectTargets(ZoneEntity caster, ZoneEntity primary, SkillDefinition template, int skillLevel, long nowUnixMs)
    {
        int range = ResolveAffectRange(template, skillLevel);
        int cx = primary.X;
        int cy = primary.Y;

        var candidates = t_affectCandidates ??= [];
        candidates.Clear();
        _aoi.CollectVisible(caster.ObjectId, candidates);
        candidates.Sort();

        var targets = new List<ZoneEntity>(candidates.Count);
        foreach (int id in candidates)
        {
            if (!_byId.TryGetValue(id, out var entity))
                continue;
            if (!IsNpcCorpse(entity, nowUnixMs))
                continue;
            if (!entity.Attackable)
                continue;
            if (entity.InstanceId != caster.InstanceId)
                continue;
            if (!VisibleTo(caster.ObjectId, entity.ObjectId))
                continue;
            if (!ZoneCombat.InCastRange(cx, cy, entity.X, entity.Y, range))
                continue;

            long remaining = entity.DecayAtMs - nowUnixMs;
            var refusal = _spoilRules.Sweep(true, entity.SpoilerObjectId, caster.ObjectId,
                SameParty(caster.ObjectId, entity.SpoilerObjectId), remaining);
            if (refusal != SweepRefusal.None)
                continue;

            targets.Add(entity);
        }

        return targets;
    }

    /// <summary>Test/diagnostics: object ids from <see cref="CorpseAffectTargets"/> in ascending order.</summary>
    internal List<int> CorpseAffectTargetIds(ZoneEntity caster, ZoneEntity primary, int skillId)
    {
        var template = _game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} is not in the catalog");
        if (!SkillDefinition.IsAreaCorpseMobTarget(template.TargetType))
            throw new InvalidOperationException($"skill {skillId} is not TARGET_AREA_CORPSE_MOB");
        int level = 1;
        if (caster.KnownSkills.TryGetValue(skillId, out var known) && known > 0)
            level = known;
        long now = NowUnixMs();
        return CorpseAffectTargets(caster, primary, template, level, now).ConvertAll(static e => e.ObjectId);
    }
}