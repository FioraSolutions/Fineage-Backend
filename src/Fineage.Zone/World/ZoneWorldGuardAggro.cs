using Fineage.Game.Quests;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>L2GuardInstance</c> proactive karma scan and ally hate (<c>AttackableAI.autoAttackCondition</c>).
/// Town/field guards only — not <c>SiegeGuard</c> or <c>BorderGuard</c>.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Retail town/field guards (<c>type=Guard</c>). Excludes siege and seven-signs border guards, which use other AI.
    /// </summary>
    internal static bool IsTownGuard(ZoneEntity npc) =>
        string.Equals(npc.NpcType, "Guard", StringComparison.Ordinal);

    /// <summary>Backward name for town-guard checks in combat AI.</summary>
    static bool IsGuard(ZoneEntity npc) => IsTownGuard(npc);

    /// <summary>
    /// aCis <c>AttackableAI.thinkActive</c>: monsters need <c>isAggressive()</c>; <c>L2GuardInstance</c> scans when
    /// <c>aggroRange &gt; 0</c> regardless of template <c>isAggressive</c> (datapack ships <c>aggressive=false</c>).
    /// </summary>
    internal bool CanRunProactiveAggroScan(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc || !TryGetProactiveAggroRange(npc, out _))
            return false;
        if (IsTownGuard(npc))
            return true;
        return npc.Aggressive && npc.Attackable;
    }

    /// <summary>aCis <c>Player.isRecentFakeDeath()</c> grace after standing up from fake death.</summary>
    bool IsRecentFakeDeath(ZoneEntity player, long now) =>
        player.Kind == ZoneEntityKind.Player && player.RecentFakeDeathUntilMs > now;

    /// <summary>
    /// aCis <c>L2Playable.isSilentMoving()</c>: skill 221 toggle (datapack often has empty <c>abnormalType</c>, so the
    /// <c>SilentMove</c> effect name is the live signal — see pinned excerpt in
    /// <c>ref/acis-382-stable/java/attackable-ai/</c>).
    /// </summary>
    bool IsSilentMoving(ZoneEntity entity)
    {
        if (HasAbnormalSlot(entity, "SilentMove"))
            return true;
        if (ActiveToggleIndex(entity, ToggleSilentMove) < 0)
            return false;
        return EffectsOf(ToggleSilentMove).Any(e =>
            e.Name.Equals("SilentMove", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// aCis GM aggro skip: invisible GM or GM access level that cannot take aggro. Fineage maps the latter to
    /// explicit staff accounts while visible; invisible staff are always skipped.
    /// </summary>
    bool GuardSkipsGmTarget(ZoneEntity player) =>
        player.Kind == ZoneEntityKind.Player
        && player.Session is not null
        && _admin.IsGmAccount(player)
        && player.Invisible;

    /// <summary>
    /// aCis guard branch: karma on the acting player (PK or their summon/pet servitor). PvP flag alone does not qualify.
    /// </summary>
    bool GuardActingPlayerHasKarma(ZoneEntity target)
    {
        if (target.Kind == ZoneEntityKind.Player)
            return target.Karma > 0;
        if (target.Summon == null)
            return false;
        var pc = OwnerOf(target);
        return pc is { Kind: ZoneEntityKind.Player } && pc.Karma > 0;
    }

    /// <summary>
    /// aCis <c>autoAttackCondition</c> for <c>L2GuardInstance</c> on a playable (player or owned summon).
    /// </summary>
    bool GuardProactivePlayableTarget(ZoneEntity guard, ZoneEntity target, int aggroRange, long now)
    {
        if (!IsTownGuard(guard) || target.Dead || target.CurHp <= 0)
            return false;
        bool playable = target.Kind == ZoneEntityKind.Player
                        || (target.Kind == ZoneEntityKind.Npc && target.Summon != null);
        if (!playable)
            return false;
        if (!ZoneCombat.WithinProactiveAggroRange(
                guard.X, guard.Y, guard.Z, target.X, target.Y, target.Z, aggroRange))
            return false;
        if (IsSilentMoving(target))
            return false;
        var owner = CreditOf(target);
        if (owner.Kind != ZoneEntityKind.Player || owner.Session is not { InWorld: true })
            return false;
        if (GuardSkipsGmTarget(owner))
            return false;
        if (IsRecentFakeDeath(owner, now))
            return false;
        if (!GuardActingPlayerHasKarma(target))
            return false;
        if (QuestMachine.IsAlliedWith(guard.NpcId, QuestMachine.AllianceOf(owner.Inventory)))
            return false;
        return CanSeePoint(guard, target.X, target.Y, target.Z);
    }

    /// <summary>
    /// aCis proactive karma hate drops when karma returns to 0. Direct hits and Mobius <c>Guard.addDamage</c> ally help
    /// (this codebase posts <see cref="HateMessage"/> with hate 10 in <c>CallGuardHelp</c>) stay valid with karma 0.
    /// </summary>
    bool GuardHateStillValid(ZoneEntity guard, ZoneEntity target)
    {
        if (!IsTownGuard(guard) || target.Kind != ZoneEntityKind.Player)
            return true;
        if (target.Karma > 0)
            return true;
        if (guard.DamageBy.ContainsKey(target.ObjectId))
            return true;
        // Proactive scan seeds hate 1; guard-help and player swings add more (see CallGuardHelp / DamageHate).
        return guard.HateList.TryGetValue(target.ObjectId, out long hate) && hate > 1;
    }

    void TryProactiveGuardPlayableScan(
        ZoneEntity npc,
        long now,
        int aggroRange,
        List<ZoneEntity> owned,
        List<ZonePresence> borderCandidates)
    {
        owned.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        foreach (var entity in owned)
        {
            if (entity.InstanceId != npc.InstanceId)
                continue;
            if (GuardProactivePlayableTarget(npc, entity, aggroRange, now))
            {
                ZoneHotPathLogs.AggroOnPlayer(npc.ObjectId, npc.Name, entity.ObjectId, aggroRange);
                Post(new HateMessage(npc.ObjectId, entity.ObjectId, 1));
                return;
            }
        }

        borderCandidates.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        foreach (var p in borderCandidates)
        {
            if (!p.AggroTarget || p.InstanceId != npc.InstanceId || p.Karma <= 0)
                continue;
            if (QuestMachine.IsAlliedWith(npc.NpcId, p.Alliance))
                continue;
            if (!ZoneCombat.WithinProactiveAggroRange(npc.X, npc.Y, npc.Z, p.X, p.Y, p.Z, aggroRange))
                continue;
            if (!_byId.TryGetValue(p.ObjectId, out var live))
                continue;
            if (GuardProactivePlayableTarget(npc, live, aggroRange, now))
            {
                ZoneHotPathLogs.AggroOnPlayer(npc.ObjectId, npc.Name, p.ObjectId, aggroRange);
                Post(new HateMessage(npc.ObjectId, p.ObjectId, 1));
                return;
            }
        }
    }

    /// <summary>aCis <c>L2GuardInstance.returnHome()</c> when thinkActive finds no hated target.</summary>
    void ThinkActiveTownGuardReturnHome(ZoneEntity npc, long now)
    {
        if (!IsTownGuard(npc) || npc.AggroTargetId > 0 || npc.Chasing || !npc.HomeSet)
            return;
        if (AtHome(npc))
        {
            if (npc.ReturningHome)
                CancelReturnHome(npc);
            return;
        }

        if (npc.ReturningHome)
        {
            if (npc.MoveActive || npc.PathfindPending || now < npc.ReturnHomeRetryAtMs)
                return;
            TryStalledReturnHomeRecovery(npc, now);
            return;
        }

        // aCis thinkActive: hated == null → L2GuardInstance.returnHome() (re-issues MOVE_TO each think cycle).
        ReturnHome(npc, now);
    }
}