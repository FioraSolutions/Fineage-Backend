using Fineage.Game;

namespace Fineage.Zone.World;

/// <summary>Movement / night gated passives: refresh only when UserInfo-visible stats actually change.</summary>
public sealed partial class ZoneWorld
{
    internal readonly record struct UserInfoCombatSlice(
        int PAtk, int MAtk, int PDef, int MDef, int PAtkSpd, int MAtkSpd, int Accuracy, int CritRate, int Evasion);

    static bool StatShownInUserInfo(CombatStat stat) =>
        stat is CombatStat.PAtk or CombatStat.MAtk or CombatStat.PDef or CombatStat.MDef
            or CombatStat.PAtkSpd or CombatStat.MAtkSpd or CombatStat.Accuracy or CombatStat.Evasion
            or CombatStat.CritRate;

    bool PlayerKnowsAnyPassive(ZoneEntity player, Func<SkillStatFunc, bool> pred)
    {
        foreach (var (skillId, _) in PassiveSkillLevels(player))
        {
            var template = _game.Skills.Find(skillId);
            if (template != null && !template.Passive)
                continue;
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

    UserInfoCombatSlice VisibleUserInfoSlice(ZoneEntity player, bool? nightOverride = null)
    {
        var s = PlayerStats(player, nightOverride);
        return new UserInfoCombatSlice(
            s.PAtk, s.MAtk, s.PDef, s.MDef, s.PAtkSpd, s.MAtkSpd, s.Accuracy, s.CritRate, s.Evasion);
    }

    bool MovementGateAffectsUserInfo(ZoneEntity player)
    {
        foreach (var (skillId, _) in PassiveSkillLevels(player))
        {
            var template = _game.Skills.Find(skillId);
            if (template != null && !template.Passive)
                continue;
            if (!_passives.TryGet(skillId, out var row))
                continue;
            foreach (var f in row.Funcs)
            {
                if (!f.Running && !f.Moving && !f.Standing)
                    continue;
                if (StatShownInUserInfo(f.Stat))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Call on simulation thread after move-active or run gait changes.</summary>
    internal void OnMovementGateContextChanged(ZoneEntity player, UserInfoCombatSlice? visibleBefore = null)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Session is not { InWorld: true })
            return;
        if (!PlayerHasMovementGatedPassive(player) || !MovementGateAffectsUserInfo(player))
            return;
        var after = VisibleUserInfoSlice(player);
        if (visibleBefore is { } b && b == after)
            return;
        MarkStatsDirty(player);
        SelfUserInfo(player);
    }

    internal void OnNightGateContextChanged(ZoneEntity player, bool priorWasNight)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Session is not { InWorld: true })
            return;
        if (!PlayerHasNightGatedPassive(player))
            return;
        InvalidatePlayerStatModsCache(player);
        var before = VisibleUserInfoSlice(player, priorWasNight);
        var after = VisibleUserInfoSlice(player);
        if (before == after)
            return;
        MarkStatsDirty(player);
        SelfUserInfo(player);
    }
}