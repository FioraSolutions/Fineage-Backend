using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// aCis <c>CharEffectList.stopEffectsOnDamage</c> for SLEEP:
    /// <c>isRemovedOnDamage &amp;&amp; (awake || skillType != SLEEP)</c> — sleep debuffs end only when
    /// <paramref name="awake"/> is true (non-DoT hits). DoT uses <c>reduceCurrentHpByDOT</c> with <c>awake=false</c>.
    /// </summary>
    void StopEffectsOnDamage(ZoneEntity target, bool awake)
    {
        if (!awake)
            return;
        bool removedSleep = false;
        for (int i = target.Abnormals.Count - 1; i >= 0; i--)
        {
            if (!IsSleepAbnormal(target.Abnormals[i]))
                continue;
            target.Abnormals.RemoveAt(i);
            removedSleep = true;
        }

        if (!removedSleep)
            return;
        if (target.Abnormals.Count == 0)
            _byId.Leave(target, ActiveSets.WithAbnormals);
        // Same client/path as natural expiry (<see cref="TickEntityAbnormals"/> after <c>TickExpired</c>).
        FanoutAbnormal(target);
    }

    /// <summary>
    /// Mobius/aCis <c>abnormalType</c> slot <c>SLEEP</c> — set when the skill is applied from <c>template.AbnormalType</c>.
    /// </summary>
    internal static bool IsSleepAbnormal(ZoneAbnormalEntry ab) =>
        ab.Slot.Length > 0 && string.Equals(ab.Slot, "SLEEP", StringComparison.OrdinalIgnoreCase);
}