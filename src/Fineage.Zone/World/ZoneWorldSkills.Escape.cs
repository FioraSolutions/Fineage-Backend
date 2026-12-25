using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Inventory;
using Fineage.Zone.Siege;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius <c>Escape</c> effect on player skills (Return 1050, Party Return 1255). Item scrolls use
/// <see cref="ZoneWorldConsumables"/> (<c>TryUseEscapeTown</c>); only <c>RequestMagicSkillUse</c> lands here.
/// </summary>
public sealed partial class ZoneWorld
{
    string? TrySkillUseEscape(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        SkillEffectCatalog.Effect escapeRow)
    {
        string escapeType = escapeRow.ReadExtra("escapeType");
        if (string.IsNullOrWhiteSpace(escapeType))
        {
            ZoneLog.Error($"[skill] skill {request.SkillId} Escape effect missing escapeType");
            return SkillProtocol.EffectMissing;
        }

        var targets = CollectEscapeTargets(session, player, request, template, level);
        if (targets.Count == 0)
        {
            IncorrectTarget(session);
            return null;
        }

        foreach (var target in targets)
        {
            if (ResolveEscapeDestination(target, escapeType) is not { } dest)
            {
                if (escapeType.Equals("CLANHALL", StringComparison.OrdinalIgnoreCase))
                    return ConsumableRules.EscapeNoClanHall;
                if (escapeType.Equals("CASTLE", StringComparison.OrdinalIgnoreCase))
                    return ConsumableRules.EscapeNoCastle;
                ZoneLog.Error(
                    $"[skill] skill {request.SkillId} Escape({escapeType}) has no destination for obj={target.ObjectId}");
                return SkillProtocol.UnsuitableTerms;
            }
        }

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        // Mobius Escape on PARTY skills: the caster is always the primary target for the cast bar / deferred hit;
        // party mates are extra relocation subjects at hit time.
        var affectedIds = targets.ConvertAll(static t => t.ObjectId);
        var cast = BuildCast(player, player, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, player, now);
        FanoutSkill(player, player, cast, targetStatus: null, casterStatus!);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);

        string loggedType = escapeType.ToUpperInvariant();
        ScheduleEffect(player, player, template, level, now, hitMs, (_, __) =>
        {
            foreach (int objectId in affectedIds)
            {
                if (!_byId.TryGetValue(objectId, out var target) || target.Dead || target.Session == null)
                    continue;
                if (ResolveEscapeDestination(target, escapeType) is not { } dest)
                    continue;
                Relocate(target, dest.X, dest.Y, dest.Z, instanceId: 0);
                SelfUserInfo(target);
                SaveVitals(target.Session, target);
                ZoneLog.Info(
                    $"escape_skill object={objectId} skill={request.SkillId} type={loggedType} -> {dest.X},{dest.Y},{dest.Z}");
            }
        });

        return null;
    }

    List<ZoneEntity> CollectEscapeTargets(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        int level)
    {
        if (template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase))
            return CollectPartyEscapeTargets(player, template, level);

        int targetId = ResolveFriendlyTargetId(session, player, request, template);
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
            return [];
        if (!IsFriendlySkillTarget(player, target, request.CtrlPressed) || target.Dead)
            return [];
        if (targetId != player.ObjectId && !VisibleTo(player.ObjectId, targetId))
            return [];
        if (template.CastRange > 0 &&
            targetId != player.ObjectId &&
            !InSkillCastRange(player, target, template.CastRange))
            return [];
        return [target];
    }

    List<ZoneEntity> CollectPartyEscapeTargets(ZoneEntity caster, SkillDefinition template, int level)
    {
        var list = new List<ZoneEntity> { caster };
        int range = ResolveAffectRange(template, level);
        if (_party.Of(caster.ObjectId) is not { } party)
            return list;
        foreach (int id in party.MemberIds)
        {
            if (id == caster.ObjectId)
                continue;
            if (!_byId.TryGetValue(id, out var member) || member.Dead || member.Session == null)
                continue;
            if (!ZoneCombat.InCastRange(caster.X, caster.Y, member.X, member.Y, range))
                continue;
            if (!VisibleTo(caster.ObjectId, id))
                continue;
            list.Add(member);
        }

        return list;
    }

    (int X, int Y, int Z)? ResolveEscapeDestination(ZoneEntity player, string escapeType)
    {
        if (escapeType.Equals("TOWN", StringComparison.OrdinalIgnoreCase))
            return TownDestination(player);
        if (escapeType.Equals("CLANHALL", StringComparison.OrdinalIgnoreCase))
            return ClanHallDestination(player);
        if (escapeType.Equals("CASTLE", StringComparison.OrdinalIgnoreCase))
            return CastleDestination(player);
        ZoneLog.Error($"[escape] unsupported escapeType '{escapeType}' for obj={player.ObjectId}");
        return null;
    }

    (int X, int Y, int Z)? CastleDestination(ZoneEntity player)
    {
        int castleId = player.CastleId;
        if (castleId <= 0 && _clan.TryGet(ClanIdFor(player.ObjectId), out var clan))
            castleId = clan.CastleId;
        if (castleId <= 0)
            return null;
        var row = CastleData.Default.Find(castleId);
        if (row == null || row.OwnerRestart.Count == 0)
        {
            ZoneLog.Error($"[escape] castle {castleId} missing OwnerRestart in castles.json");
            return null;
        }

        var restart = row.OwnerRestart[Rng(_respawnRandom, player).Next(row.OwnerRestart.Count)];
        return (restart.X, restart.Y, restart.Z);
    }
}