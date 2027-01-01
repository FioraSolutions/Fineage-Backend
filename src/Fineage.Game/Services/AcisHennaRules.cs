using Fineage.Game;

namespace Fineage.Game.Services;

/// <summary>
/// aCis Interlude C6 henna rules (pinned <c>model.actor.player.HennaList</c> rev 382 + <c>recalcHennaStats</c>):
/// slot count by class transfer tier and level gates, +5 positive stat cap, duplicate symbol guard.
/// </summary>
public static class AcisHennaRules
{
    /// <summary>aCis <c>MAX_HENNA_STAT_VALUE</c> — positive bonuses per base stat after sum.</summary>
    public const int MaxPositiveBonusPerStat = 5;

    /// <summary>Expertise D / first class transfer — 2 tattoo slots when class level ≥ 1.</summary>
    public const int FirstClassSlotMinLevel = 20;

    /// <summary>Expertise C / second class transfer — 3 tattoo slots when class level ≥ 2.</summary>
    public const int SecondClassSlotMinLevel = 40;

    /// <summary>
    /// aCis <c>HennaList.getMaxSize()</c> with C6 level gates (20 / 40) on top of class tier.
    /// </summary>
    public static int MaxSlots(int classLevel, int playerLevel)
    {
        if (classLevel < 1 || playerLevel < FirstClassSlotMinLevel)
            return 0;
        if (classLevel >= 2 && playerLevel >= SecondClassSlotMinLevel)
            return HennaCatalog.SlotCount;
        return 2;
    }

    /// <summary>Worn dyes with id &gt; 0 across all persisted slots.</summary>
    public static int CountWorn(ReadOnlySpan<int> dyeIds)
    {
        int count = 0;
        foreach (int id in dyeIds)
        {
            if (id > 0)
                count++;
        }
        return count;
    }

    public static int EmptySlots(int classLevel, int playerLevel, ReadOnlySpan<int> dyeIds) =>
        Math.Max(0, MaxSlots(classLevel, playerLevel) - CountWorn(dyeIds));

    /// <summary>aCis <c>indexOf</c> — duplicate symbol id in any slot.</summary>
    public static bool IsDuplicate(ReadOnlySpan<int> dyeIds, int dyeId)
    {
        if (dyeId <= 0)
            return false;
        foreach (int id in dyeIds)
        {
            if (id == dyeId)
                return true;
        }
        return false;
    }

    /// <summary>First free slot in <c>0..maxSlots-1</c>, or -1.</summary>
    public static int FindEmptySlot(int maxSlots, ReadOnlySpan<int> dyeIds)
    {
        int limit = Math.Min(maxSlots, dyeIds.Length);
        for (int i = 0; i < limit; i++)
        {
            if (dyeIds[i] <= 0)
                return i;
        }
        return -1;
    }

    /// <summary>aCis <c>Henna.canBeUsedBy</c> — class list from henna row (empty = all).</summary>
    public static bool CanUseDye(HennaDefinition dye, int classId) =>
        dye.ClassIds.Count == 0 || dye.ClassIds.Contains(classId);

    /// <summary>
    /// Sum worn dyes then clamp each stat with <see cref="Math.Min(int, int)"/> to
    /// <see cref="MaxPositiveBonusPerStat"/> (negatives unchanged).
    /// </summary>
    public static HennaStatBonus RecalculateStats(HennaCatalog catalog, ReadOnlySpan<int> dyeIds)
    {
        HennaStatBonus raw = catalog.SumUncapped(dyeIds);
        return new HennaStatBonus(
            CapPositive(raw.Str),
            CapPositive(raw.Con),
            CapPositive(raw.Dex),
            CapPositive(raw.Int),
            CapPositive(raw.Men),
            CapPositive(raw.Wit));
    }

    static int CapPositive(int value) =>
        value > MaxPositiveBonusPerStat ? MaxPositiveBonusPerStat : value;
}