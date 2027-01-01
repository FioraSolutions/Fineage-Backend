using Fineage.Game;
using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

public readonly record struct AcisDispelSkillMeta(
    bool IsDebuff,
    bool IsToggle,
    bool IsDance,
    bool CanBeDispeled,
    int MagicLevel,
    int AbnormalTimeSeconds);

public static partial class ZoneAbnormals
{
    public delegate bool AcisDispelSkillLookup(int skillId, int skillLevel, out AcisDispelSkillMeta meta);

    /// <summary>aCis Cancel.java / EffectCancel: strip buffs (dances first), per-effect cancel rolls.</summary>
    public static int AcisCancelBuffs(
        IList<ZoneAbnormalEntry> list,
        int maxRemove,
        int cancelMagicLevel,
        double skillPower,
        double cancelVulnMultiplier,
        int minRate,
        int maxRate,
        long nowUnixMs,
        Random rnd,
        AcisDispelSkillLookup lookup)
    {
        if (maxRemove <= 0 || list.Count == 0)
            return 0;
        int removed = 0;
        removed += AcisCancelBuffPass(list, maxRemove - removed, cancelMagicLevel, skillPower, cancelVulnMultiplier,
            minRate, maxRate, nowUnixMs, rnd, lookup, dancesOnly: true);
        if (removed < maxRemove)
            removed += AcisCancelBuffPass(list, maxRemove - removed, cancelMagicLevel, skillPower, cancelVulnMultiplier,
                minRate, maxRate, nowUnixMs, rnd, lookup, dancesOnly: false);
        return removed;
    }

    static int AcisCancelBuffPass(
        IList<ZoneAbnormalEntry> list,
        int maxRemove,
        int cancelMagicLevel,
        double skillPower,
        double cancelVulnMultiplier,
        int minRate,
        int maxRate,
        long nowUnixMs,
        Random rnd,
        AcisDispelSkillLookup lookup,
        bool dancesOnly)
    {
        if (maxRemove <= 0)
            return 0;
        int removed = 0;
        int lastCanceledSkillId = 0;
        for (int i = list.Count - 1; i >= 0 && removed < maxRemove; i--)
        {
            var entry = list[i];
            if (!entry.StackInUse)
                continue;
            if (!lookup(entry.Id, entry.SkillLevel, out var meta))
                continue;
            if (meta.IsDebuff || meta.IsToggle || !meta.CanBeDispeled)
                continue;
            if (dancesOnly != meta.IsDance)
                continue;
            if (entry.Id == lastCanceledSkillId)
            {
                RemoveAt(list, i);
                removed++;
                continue;
            }

            int periodSec = EffectPeriodSeconds(meta, entry, nowUnixMs);
            int chance = ZoneCombat.CalcAcisCancelBuffChancePercent(
                periodSec, cancelMagicLevel, meta.MagicLevel, skillPower, cancelVulnMultiplier, minRate, maxRate);
            if (!ZoneCombat.RollAcisCancel(rnd, chance))
                continue;
            lastCanceledSkillId = entry.Id;
            RemoveAt(list, i);
            removed++;
        }

        return removed;
    }

    /// <summary>aCis EffectCancelDebuff / CANCEL_DEBUFF: dispellable debuffs only.</summary>
    public static int AcisCancelDebuffs(
        IList<ZoneAbnormalEntry> list,
        int maxRemove,
        int cancelMagicLevel,
        double debuffVulnMultiplier,
        long nowUnixMs,
        Random rnd,
        AcisDispelSkillLookup lookup,
        int minRate = 25,
        int maxRate = 75)
    {
        if (maxRemove <= 0 || list.Count == 0)
            return 0;
        int removed = 0;
        int lastCanceledSkillId = 0;
        for (int i = list.Count - 1; i >= 0 && removed < maxRemove; i--)
        {
            var entry = list[i];
            if (!entry.StackInUse)
                continue;
            if (!lookup(entry.Id, entry.SkillLevel, out var meta))
                continue;
            if (!meta.IsDebuff || !meta.CanBeDispeled)
                continue;
            if (entry.Id == lastCanceledSkillId)
            {
                RemoveAt(list, i);
                removed++;
                continue;
            }

            int remaining = Math.Max(0, (int)((entry.ExpiresAtUnixMs - nowUnixMs) / 1000));
            int chance = ZoneCombat.CalcAcisCancelDebuffChancePercent(
                remaining, cancelMagicLevel, meta.MagicLevel, debuffVulnMultiplier, minRate, maxRate);
            if (!ZoneCombat.RollAcisCancel(rnd, chance))
                continue;
            lastCanceledSkillId = entry.Id;
            RemoveAt(list, i);
            removed++;
        }

        return removed;
    }

    /// <summary>
    /// Mobius slot dispel with aCis per-entry cancel rolls (Warrior/Mage Bane). Only matches active entries.
    /// </summary>
    public static int DispelBySlotAcis(
        IList<ZoneAbnormalEntry> list,
        string slot,
        int maxRemove,
        int cancelMagicLevel,
        double skillPower,
        double cancelVulnMultiplier,
        int minRate,
        int maxRate,
        long nowUnixMs,
        Random rnd,
        AcisDispelSkillLookup lookup)
    {
        if (string.IsNullOrWhiteSpace(slot) || maxRemove <= 0)
            return 0;
        int removed = 0;
        for (int i = list.Count - 1; i >= 0 && removed < maxRemove; i--)
        {
            var entry = list[i];
            if (!entry.StackInUse)
                continue;
            if (entry.Slot is not { Length: > 0 } entrySlot ||
                !string.Equals(entrySlot, slot, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!lookup(entry.Id, entry.SkillLevel, out var meta))
                continue;
            if (meta.IsDebuff || meta.IsToggle || !meta.CanBeDispeled)
                continue;
            int periodSec = EffectPeriodSeconds(meta, entry, nowUnixMs);
            int chance = ZoneCombat.CalcAcisCancelBuffChancePercent(
                periodSec, cancelMagicLevel, meta.MagicLevel, skillPower, cancelVulnMultiplier, minRate, maxRate);
            if (!ZoneCombat.RollAcisCancel(rnd, chance))
                continue;
            RemoveAt(list, i);
            removed++;
        }

        return removed;
    }

    static int EffectPeriodSeconds(AcisDispelSkillMeta meta, ZoneAbnormalEntry entry, long nowUnixMs)
    {
        if (meta.AbnormalTimeSeconds > 0)
            return meta.AbnormalTimeSeconds;
        int remaining = Math.Max(0, (int)((entry.ExpiresAtUnixMs - nowUnixMs) / 1000));
        return Math.Max(1, remaining);
    }

    public static AcisDispelSkillLookup CreateDispelLookup(
        Func<int, SkillDefinition?> findSkill) =>
        (int skillId, int skillLevel, out AcisDispelSkillMeta meta) =>
        {
            meta = default;
            var template = findSkill(skillId);
            if (template == null)
                return false;
            int ml = template.TryLevelData(Math.Max(1, skillLevel), out var ld) ? ld.MagicLevel : 0;
            meta = new AcisDispelSkillMeta(
                template.IsDebuff,
                SkillPersistRules.IsToggle(template),
                SkillPersistRules.IsDance(skillId),
                template.CanBeDispeled,
                ml,
                template.AbnormalTimeSeconds);
            return true;
        };
}