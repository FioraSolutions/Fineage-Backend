using Fineage.Game.Skills;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis Interlude C6 <c>L2Skill.getTargetList</c> for <c>TARGET_PARTY</c> / <c>TARGET_PARTY_MEMBER</c>
/// (pinned <c>ref/acis-382-stable</c> — full <c>L2Skill.java</c> case TARGET_PARTY ~1508–1549).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Living party members and their living summons within <see cref="ResolveAffectRange"/> of the caster (3D + collision).
    /// The caster is always included when alive. Dead members and out-of-range mates are skipped.
    /// </summary>
    List<ZoneEntity> CollectPartyAffectTargets(ZoneEntity caster, SkillDefinition template, int level)
    {
        var list = new List<ZoneEntity>();
        int radius = ResolveAffectRange(template, level);
        void TryAdd(ZoneEntity? entity)
        {
            if (entity == null || entity.Dead || entity.CurHp <= 0)
                return;
            if (entity.InstanceId != caster.InstanceId)
                return;
            if (list.Exists(e => e.ObjectId == entity.ObjectId))
                return;
            if (!ReferenceEquals(entity, caster) && !InPartySkillAffectRange(caster, entity, radius))
                return;
            list.Add(entity);
        }

        TryAdd(caster);

        if (caster.Kind == ZoneEntityKind.Npc && caster.Summon != null)
        {
            // Summon casting: owner within radius (aCis Summon branch).
            TryAdd(OwnerOf(caster));
        }
        else if (caster.Kind == ZoneEntityKind.Player)
        {
            TryAdd(SummonOf(caster));
            if (_party.Of(caster.ObjectId) is not { } party)
                return list;
            foreach (int id in party.MemberIds)
            {
                if (id == caster.ObjectId)
                    continue;
                if (!_byId.TryGetValue(id, out var member))
                    continue;
                TryAdd(member);
                TryAdd(SummonOf(member));
            }
        }

        return list;
    }

    bool InPartySkillAffectRange(ZoneEntity caster, ZoneEntity target, int affectRange) =>
        ZoneCombat.InPartyKillRange(
            caster.X, caster.Y, caster.Z, CollisionRadiusOf(caster),
            target.X, target.Y, target.Z, CollisionRadiusOf(target),
            range: affectRange);

    /// <summary>aCis <c>TARGET_PARTY_MEMBER</c> eligibility (same party leader object, self, owner pet link).</summary>
    bool IsPartyMemberSkillTarget(ZoneEntity caster, ZoneEntity target)
    {
        if (target.Dead || target.CurHp <= 0)
            return false;
        if (ReferenceEquals(caster, target))
            return true;
        if (caster.Kind == ZoneEntityKind.Player && target.Kind == ZoneEntityKind.Npc && target.Summon != null &&
            ReferenceEquals(SummonOf(caster), target))
            return true;
        if (caster.Kind == ZoneEntityKind.Npc && caster.Summon != null && OwnerOf(caster) is { } owner &&
            ReferenceEquals(owner, target))
            return true;
        if (caster.Kind != ZoneEntityKind.Player || target.Kind != ZoneEntityKind.Player)
            return false;
        var partyA = _party.Of(caster.ObjectId);
        var partyB = _party.Of(target.ObjectId);
        return partyA != null && partyB != null && partyA.PartyId == partyB.PartyId;
    }
}