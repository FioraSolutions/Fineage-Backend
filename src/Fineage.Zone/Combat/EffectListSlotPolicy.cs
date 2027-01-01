using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

/// <summary>
/// aCis C6 buff slot caps and eviction from pinned <c>CharEffectList.addEffectFromQueue</c> /
/// <c>getBuffCount</c> / <c>Creature.getMaxBuffCount</c>.
/// </summary>
public static class EffectListSlotPolicy
{
    public const int MaxBuffsBase = 20;
    public const int DivineInspirationSkillId = 1405;

    /// <summary>aCis <c>Creature.getMaxBuffCount</c>: Config.MAX_BUFFS_AMOUNT + Divine Inspiration level.</summary>
    public static int MaxBuffCount(int divineInspirationLevel) =>
        MaxBuffsBase + Math.Max(0, divineInspirationLevel);

    /// <summary>
    /// aCis <c>CharEffectList.doesStack</c>: incoming shares a stackType with a normal buff already on the bar.
    /// </summary>
    public static bool DoesStack(
        IEnumerable<ZoneAbnormalEntry> buffs,
        string incomingStackType,
        SkillResolver resolve)
    {
        if (string.IsNullOrEmpty(incomingStackType) ||
            string.Equals(incomingStackType, "none", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var e in buffs)
        {
            if (IsDebuffBucket(e, resolve))
                continue;
            if (string.Equals(e.StackType, incomingStackType, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Evict oldest matching buff slots before adding a non-stacking buff (aCis CharEffectList ~690–725).
    /// Returns true when the incoming herb is rejected at cap (herbs never evict).
    /// </summary>
    public static bool TryPrepareBuffSlot(
        IList<ZoneAbnormalEntry> list,
        string incomingStackType,
        string incomingAcisSkillType,
        bool incomingIsHerb,
        bool incomingSevenSigns,
        int maxBuffCount,
        SkillResolver resolve)
    {
        if (incomingIsHerb && CountBuffSlots(list, resolve) >= maxBuffCount)
            return true;

        if (DoesStack(list, incomingStackType, resolve) || incomingSevenSigns)
            return false;

        if (!CountsTowardBuffCap(incomingAcisSkillType))
            return false;

        int toRemove = CountBuffSlots(list, resolve) - maxBuffCount;
        if (toRemove < 0)
            return false;

        for (int i = 0; i < list.Count && toRemove >= 0; i++)
        {
            var e = list[i];
            if (!TryBucketSkillType(e, resolve, out var skillType) || !CountsTowardBuffCap(skillType))
                continue;
            list.RemoveAt(i);
            i--;
            toRemove--;
        }

        return false;
    }

    /// <summary>
    /// aCis <c>CharEffectList.getBuffCount</c> — songs/dances/toggles/debuffs are excluded.
    /// </summary>
    public static int CountBuffSlots(IEnumerable<ZoneAbnormalEntry> list, SkillResolver resolve)
    {
        int count = 0;
        foreach (var e in list)
        {
            if (IsDebuffBucket(e, resolve))
                continue;
            if (SkillPersistRules.IsDance(e.Id))
                continue;
            if (resolve.IsToggle(e.Id))
                continue;
            if (!TryBucketSkillType(e, resolve, out var skillType))
                continue;
            if (CountsTowardBuffCap(skillType))
                count++;
        }

        return count;
    }

    public static int CountActiveDances(IEnumerable<ZoneAbnormalEntry> list) =>
        list.Count(e => SkillPersistRules.IsDance(e.Id));

    static bool IsDebuffBucket(ZoneAbnormalEntry e, SkillResolver resolve) =>
        resolve.IsDebuff(e.Id);

    static bool TryBucketSkillType(ZoneAbnormalEntry e, SkillResolver resolve, out string skillType)
    {
        skillType = "";
        if (resolve.TryAcisSkillType(e.Id, out var type))
        {
            skillType = type;
            return true;
        }

        return false;
    }

    /// <summary>aCis switch in <c>getBuffCount</c> / eviction loop.</summary>
    public static bool CountsTowardBuffCap(string acisSkillType) =>
        acisSkillType is "BUFF" or "REFLECT" or "HEAL_PERCENT" or "HEAL_STATIC" or "MANAHEAL_PERCENT" or "COMBATPOINTHEAL";

    /// <summary>Resolves skill metadata for buff-cap rules without pulling ZoneWorld into this type.</summary>
    public readonly struct SkillResolver
    {
        readonly Func<int, bool> _isDebuff;
        readonly Func<int, bool> _isToggle;
        readonly Func<int, string?> _acisSkillType;

        public SkillResolver(Func<int, bool> isDebuff, Func<int, bool> isToggle, Func<int, string?> acisSkillType)
        {
            _isDebuff = isDebuff;
            _isToggle = isToggle;
            _acisSkillType = acisSkillType;
        }

        public bool IsDebuff(int skillId) => _isDebuff(skillId);
        public bool IsToggle(int skillId) => _isToggle(skillId);

        public bool TryAcisSkillType(int skillId, out string skillType)
        {
            skillType = _acisSkillType(skillId) ?? "";
            return skillType.Length > 0;
        }
    }
}