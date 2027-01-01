using Fineage.Game.Skills;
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
            if (!IsSleepEffect(target.Abnormals[i]))
                continue;
            target.Abnormals.RemoveAt(i);
            removedSleep = true;
        }

        if (!removedSleep)
            return;
        if (target.Abnormals.Count == 0)
            _byId.Leave(target, ActiveSets.WithAbnormals);
        SyncImmobilizeMovementAllow(target);
        FanoutAbnormal(target);
    }

    bool IsSleepEffect(ZoneAbnormalEntry ab)
    {
        if (string.Equals(ab.Slot, "SLEEP", StringComparison.OrdinalIgnoreCase))
            return true;
        SkillDefinition? skill = _game.Skills.Find(ab.Id);
        if (skill is null)
        {
            ZoneLog.Error($"sleep wake: abnormal skillId={ab.Id} missing from {SkillCatalog.FileName}");
            return false;
        }

        return string.Equals(skill.AcisSkillType, "SLEEP", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>When SLEEP ends from damage, skip further movement sync if another immobilize remains.</summary>
    void SyncImmobilizeMovementAllow(ZoneEntity target)
    {
        if (target.Abnormals.Any(IsSleepEffect))
            return;
        if (target.Abnormals.Any(a =>
                a.Slot.Length > 0 && (ActionBlockSlots.Contains(a.Slot) || ImmobilizeSlots.Contains(a.Slot))))
            return;
    }
}