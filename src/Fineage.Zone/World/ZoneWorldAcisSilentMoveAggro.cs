namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>AttackableAI.autoAttackCondition</c> Silent Move gate on playables
/// (<c>ref/acis-382-stable/java/attackable-ai/AttackableAI-autoAttackCondition-guard-excerpt.java</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// aCis <c>L2Playable.isSilentMoving()</c>: skill 221 toggle (datapack often has empty <c>abnormalType</c>, so the
    /// <c>SilentMove</c> effect name is the live signal).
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
    /// aCis: playable under Silent Move is ignored unless the NPC is a raid or has <c>seeThroughSilentMove</c>.
    /// </summary>
    bool PlayableSilentMoveBlocksAggro(ZoneEntity npc, ZoneEntity playable)
    {
        if (!IsSilentMoving(playable))
            return false;
        if (IsRaidForEffects(npc))
            return false;
        return !npc.SeeThroughSilentMove;
    }

    /// <summary>aCis <c>getActiveWeaponInstance() != null</c> on the acting player.</summary>
    static bool PlayerHasEquippedWeapon(ZoneEntity player) =>
        player.Kind == ZoneEntityKind.Player
        && player.Inventory?.GetEquipped(Fineage.Game.PaperdollSlot.RHand) != null;
}