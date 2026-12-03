using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius <c>Creature.checkDoCastConditions</c> / <c>beginCast</c> item gates: the skill's <c>itemConsumeId</c> is
/// destroyed when the cast <b>starts</b> (<c>beginCast</c> → <c>destroyItemByItemId("Consume", …)</c>, right after the
/// refusals and before <c>MagicSkillUse</c> goes out), not when the hit lands.
/// </summary>
/// <remarks>
/// Spending it at hit time put an inventory write inside the region body that resolves the pending hit, and the
/// economy ledger refuses a move there ("ledger moves are numbered on the scheduler thread"). The exception killed the
/// whole <c>pending-hits</c> stage, so the cast was paid but the hit never applied: Death Spike reported the target out
/// of range and dealt nothing, and every summon skill (Kat the Cat, Corrupted Man) finished its cast without spawning
/// the servitor. The spend belongs to the cast start, where the command runs on the scheduler thread.
/// </remarks>
public sealed partial class ZoneWorld
{
    int ChargeCostOf(SkillDefinition template, ZoneEntity player, int skillId) =>
        SkillCastConditionCharges.Required(template.CastCondition, player.KnownSkills.GetValueOrDefault(skillId, 1));

    void SpendChargesAtCastStart(ZoneEntity player, int amount)
    {
        if (amount > 0)
            SpendForceCharges(player, amount);
    }

    /// <summary>
    /// Mobius <c>beginCast</c>: force charges and the skill's consumable are spent as the cast starts, so the hit timer
    /// that follows only rolls damage / applies the effect. Returns <see langword="false"/> when the bag is short
    /// (<c>INCORRECT_ITEM_COUNT_2</c> + <c>abortCast</c>), which refuses the cast before it is paid.
    /// </summary>
    bool ArmCastResources(ZoneSession? session, ZoneEntity player, SkillDefinition template, SkillLevelData levelData)
    {
        int charge = ChargeCostOf(template, player, player.KnownSkills.GetValueOrDefault(template.SkillId, 1));
        if (charge > 0)
            SpendChargesAtCastStart(player, charge);
        if (levelData.ItemConsumeId <= 0 || levelData.ItemConsumeCount <= 0)
            return true;
        if (session == null)
            return (player.Inventory?.CountOf(levelData.ItemConsumeId) ?? 0) >= levelData.ItemConsumeCount;
        return ConsumeSkillItems(session, player, levelData);
    }
}
