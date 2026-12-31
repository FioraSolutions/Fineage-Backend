using Fineage.Game;

namespace Fineage.Zone.World;

/// <summary>Movement / night gated passives: refresh only when UserInfo-visible stats actually change.</summary>
public sealed partial class ZoneWorld
{
    static readonly HashSet<CombatStat> MovementUserInfoStats =
    [
        CombatStat.Evasion // Esprit is regen-only; Acrobatic Move 225 affects evasion while running.
    ];

    static readonly HashSet<CombatStat> NightUserInfoStats =
    [
        CombatStat.Accuracy // Shadow Sense 294
    ];

    bool PlayerKnowsAnyPassive(ZoneEntity player, Func<SkillStatFunc, bool> pred)
    {
        foreach (var (skillId, _) in ActivePassiveLevels(player))
        {
            if (!_passives.TryGet(skillId, out var row))
                continue;
            foreach (var f in row.Funcs)
            {
                if (pred(f))
                    return true;
            }
        }
        return false;
    }

    bool PlayerHasMovementGatedPassive(ZoneEntity player) =>
        PlayerKnowsAnyPassive(player, f => f.Running || f.Moving || f.Standing);

    bool PlayerHasNightGatedPassive(ZoneEntity player) =>
        PlayerKnowsAnyPassive(player, f => f.Night is not null);

    (int PAtkSpd, int MAtkSpd, int Accuracy, int Evasion, int CritRate) VisibleUserInfoSlice(ZoneEntity player, bool? nightOverride = null)
    {
        var s = PlayerStats(player, nightOverride);
        return (s.PAtkSpd, s.MAtkSpd, s.Accuracy, s.Evasion, s.CritRate);
    }

    /// <summary>Call on simulation thread after move-active or run gait changes.</summary>
    internal void OnMovementGateContextChanged(ZoneEntity player, (int PAtkSpd, int MAtkSpd, int Accuracy, int Evasion, int CritRate)? visibleBefore = null)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Session is not { InWorld: true })
            return;
        if (!PlayerHasMovementGatedPassive(player))
            return;
        if (!MovementGateAffectsUserInfo(player))
            return;
        var after = VisibleUserInfoSlice(player);
        if (visibleBefore is { } b && b == after)
            return;
        MarkStatsDirty(player);
        SelfUserInfo(player);
    }

    bool MovementGateAffectsUserInfo(ZoneEntity player)
    {
        foreach (var (skillId, _) in ActivePassiveLevels(player))
        {
            if (!_passives.TryGet(skillId, out var row))
                continue;
            foreach (var f in row.Funcs)
            {
                if (!f.Running && !f.Moving && !f.Standing)
                    continue;
                if (MovementUserInfoStats.Contains(f.Stat) || SkillStatOrderCatalog.NeedsOrderedFold(f.Stat))
                    return true;
            }
        }
        return false;
    }

    internal void OnNightGateContextChanged(ZoneEntity player, (int PAtkSpd, int MAtkSpd, int Accuracy, int Evasion, int CritRate)? visibleBefore = null)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Session is not { InWorld: true })
            return;
        if (!PlayerHasNightGatedPassive(player))
            return;
        var after = VisibleUserInfoSlice(player);
        if (visibleBefore is { } b && b == after)
            return;
        MarkStatsDirty(player);
        SelfUserInfo(player);
    }
}