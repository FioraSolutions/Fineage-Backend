using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Inventory overload: load limit, penalty level, and the client notification (aCis
/// <c>Player.refreshOverloaded</c>, pinned at <c>ref/acis-382-stable/java/player/Player-maxLoad-weight-excerpt.java</c>).
/// <para>
/// The level comes from <see cref="WeightPenalty.Level"/> over
/// <c>Inventory.TotalWeight * 1000 / getMaxLoad()</c> (no weight-penalty subtraction on aCis). aCis applies skill 4270
/// at that level; funcs fold through <see cref="FoldWeightPenalty"/> as a virtual passive on the persisted skill book.
/// </para>
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis inventory total weight (template weight × count).</summary>
    internal static long CurrentLoadOf(ZoneEntity player) => player.Inventory?.TotalWeight ?? 0;

    /// <summary>
    /// aCis <c>Player.getMaxLoad</c>: <c>calcStat(Stats.MAX_LOAD, base * AltWeightLimit)</c> with base from effective CON.
    /// All passive <c>maxLoad</c> funcs (mul/add) fold on <see cref="CombatStat.WeightLimit"/>.
    /// </summary>
    internal int MaxLoadOf(ZoneEntity player)
    {
        int con = PlayerClasses.TryGet(player.ClassId, out var template) && template != null
            ? EffectiveAttributes(player, template).Con
            : 43;
        int baseLoad = WeightPenalty.BaseMaxLoad(con, ZoneWeightSettings.AltWeightLimit);
        return (int)PlayerStatMods(player).Apply(CombatStat.WeightLimit, (double)baseLoad);
    }

    /// <summary>The level <see cref="WeightPenalty.Level"/> would return right now (aCis: no bonus subtraction).</summary>
    internal int WeightPenaltyLevelOf(ZoneEntity player) =>
        WeightPenalty.Level(CurrentLoadOf(player), MaxLoadOf(player));

    /// <summary>
    /// aCis <c>refreshOverloaded</c>: recompute the level and, when it moved, refresh speeds and tell the client
    /// (<c>UserInfo</c> + <c>EtcStatusUpdate</c> on the pin).
    /// </summary>
    /// <returns>True when the penalty level changed.</returns>
    internal bool RefreshWeightPenalty(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player || player.Inventory == null)
            return false;

        int level = WeightPenaltyLevelOf(player);
        if (level == player.WeightPenaltyLevel)
            return false;

        int before = player.WeightPenaltyLevel;
        player.WeightPenaltyLevel = level;
        ZoneLog.Info($"[weight] obj={player.ObjectId} penalty={before}->{level} load={CurrentLoadOf(player)} max={MaxLoadOf(player)}");

        RefreshRunSpeedAndFanout(player);
        FanoutNetEtcStatus(player);
        return true;
    }

    /// <summary>
    /// aCis self-only <c>EtcStatusUpdate</c>. Skipped before the session is in world — enter sends its own copy.
    /// </summary>
    void FanoutNetEtcStatus(ZoneEntity player)
    {
        if (NetBridge == null || player.Session is not { InWorld: true })
            return;
        NetBridge.FanoutEtcStatusUpdate([player.ObjectId], EtcStatusOf(player, InDangerArea(player)));
    }

    /// <summary>Net enter path: the same EtcStatusUpdate a client would get from <c>refreshOverloaded</c>.</summary>
    internal bool TryBuildNetEtcStatus(ZoneSession session, out Fineage.Protocol.EtcStatusUpdateMsg status)
    {
        if (_byId.TryGetValue(session.ObjectId, out var e) && e.Kind == ZoneEntityKind.Player && e.Inventory != null)
        {
            status = EtcStatusOf(e, InDangerArea(e));
            return true;
        }
        status = null!;
        return false;
    }

    /// <summary>Recompute penalty after every inventory write (<c>SaveInventory</c> hook).</summary>
    void RefreshWeightPenaltyAfterInventoryChange(ZoneSession session)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var entity))
            return;
        if (entity.Kind != ZoneEntityKind.Player || !ReferenceEquals(entity.Session, session))
            return;
        RefreshWeightPenalty(entity);
        if (!session.InWorld)
            return;
        if (InventoryPersistDeferred)
            MarkPendingDeferredWeightUserInfo(entity);
        else
            SelfUserInfo(entity);
    }

    internal static Fineage.Protocol.EtcStatusUpdateMsg EtcStatusOf(ZoneEntity player, bool dangerArea = false) => new()
    {
        WireGeneration = RequireWireGeneration(player),
        Charges = player.ForceCharges,
        WeightPenalty = player.WeightPenaltyLevel,
        ChatBlocked = false,
        DangerArea = dangerArea,
        GradePenalty = player.WeaponGradePenalty > 0 || player.ArmorGradePenalty > 0,
        CharmOfCourage = false,
        DeathPenalty = player.DeathPenaltyLevel
    };

    CombatStatMods? FoldWeightPenalty(ZoneEntity player, CombatStatMods? mods) =>
        FoldVirtualPassive(mods, WeightPenalty.SkillId, player.WeightPenaltyLevel);

    /// <summary>
    /// aCis grade penalty stats (pinned <c>PcStat-expertise-penalty-excerpt.java</c>): armor piece count drives
    /// run/cast speed ×0.84^n and evasion −2n; weapon boolean drives accuracy −20. Skill 4267 is a marker only — no funcs.
    /// </summary>
    CombatStatMods? FoldExpertisePenalty(ZoneEntity player, CombatStatMods? mods)
    {
        int armor = player.ArmorGradePenalty;
        bool weapon = player.WeaponGradePenalty > 0;
        if (armor <= 0 && !weapon)
            return mods;

        var target = mods is null || ReferenceEquals(mods, CombatStatMods.None) ? new CombatStatMods() : mods;
        if (armor > 0)
        {
            double factor = GradePenalty.ArmorSpeedMultiplier(armor);
            target.Add(new SkillStatFunc(CombatStat.RunSpd, 'm', new[] { factor }), 1);
            target.Add(new SkillStatFunc(CombatStat.MAtkSpd, 'm', new[] { factor }), 1);
            target.Add(new SkillStatFunc(CombatStat.Evasion, 's', new[] { (double)GradePenalty.ArmorEvasionSub(armor) }), 1);
        }

        if (weapon)
            target.Add(new SkillStatFunc(CombatStat.Accuracy, 's', new[] { (double)GradePenalty.WeaponAccuracyPenalty }), 1);

        return target;
    }

    CombatStatMods? FoldDeathPenalty(ZoneEntity player, CombatStatMods? mods) =>
        FoldVirtualPassive(mods, DeathPenalty.SkillId,
            Math.Clamp(player.DeathPenaltyLevel, 0, DeathRuleCatalog.MaxDeathPenaltyLevel));

    CombatStatMods? FoldVirtualPassive(CombatStatMods? mods, int skillId, int level)
    {
        if (level <= 0 || !_passives.TryGet(skillId, out var effect))
            return mods;
        var target = mods is null || ReferenceEquals(mods, CombatStatMods.None) ? new CombatStatMods() : mods;
        foreach (var func in effect.Funcs)
            target.Add(func, level);
        return target;
    }
}