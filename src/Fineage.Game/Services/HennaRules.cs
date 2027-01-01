using Fineage.Game;

namespace Fineage.Game.Services;

/// <summary>
/// aCis Interlude C6 <c>HennaList</c> / <c>Henna</c> dye rules: wearable slot count by class rank,
/// +5 cap on positive stat totals per base stat (negatives uncapped), class eligibility.
/// </summary>
public static class HennaRules
{
    public const int MaxPositiveBonusPerStat = 5;
    public const int PhysicalSlotCount = 3;

    /// <summary>aCis <c>HennaList.getMaxSize()</c>: base class cannot wear; 1st transfer gets 2 slots; 2nd+ gets 3.</summary>
    public static int MaxWearSlots(int classLevel) => classLevel switch
    {
        < 1 => 0,
        1 => 2,
        _ => PhysicalSlotCount
    };

    /// <summary>Empty wear slots within the class rank limit (ignores blocked physical slots).</summary>
    public static int EmptySlotCount(int classLevel, ReadOnlySpan<int> dyeIds)
    {
        int max = MaxWearSlots(classLevel);
        if (max <= 0)
            return 0;

        int worn = 0;
        for (int i = 0; i < max && i < dyeIds.Length; i++)
        {
            if (dyeIds[i] > 0)
                worn++;
        }

        return Math.Max(0, max - worn);
    }

    /// <summary>First free slot index within <see cref="MaxWearSlots"/>, or -1 when full / ineligible.</summary>
    public static int FindEmptySlotIndex(int classLevel, ReadOnlySpan<int> dyeIds)
    {
        int max = MaxWearSlots(classLevel);
        for (int i = 0; i < max && i < dyeIds.Length; i++)
        {
            if (dyeIds[i] <= 0)
                return i;
        }

        return -1;
    }

    /// <summary>aCis <c>Henna.canBeUsedBy</c>: empty class list means all classes; otherwise explicit ids only.</summary>
    public static bool CanUseDye(HennaDefinition dye, int playerClassId)
    {
        ArgumentNullException.ThrowIfNull(dye);
        return dye.ClassIds.Count == 0 || dye.ClassIds.Contains(playerClassId);
    }

    /// <summary>True when the symbol id is already worn in an active slot.</summary>
    public static bool IsAlreadyWorn(ReadOnlySpan<int> dyeIds, int dyeId, int classLevel)
    {
        if (dyeId <= 0)
            return false;

        int max = MaxWearSlots(classLevel);
        for (int i = 0; i < max && i < dyeIds.Length; i++)
        {
            if (dyeIds[i] == dyeId)
                return true;
        }

        return false;
    }

    /// <summary>
    /// aCis <c>HennaList.recalculateStats()</c>: sum all worn dyes, then clamp each stat to
    /// <see cref="MaxPositiveBonusPerStat"/> (negatives stay uncapped).
    /// </summary>
    public static HennaStatBonus ApplyPositiveCap(HennaStatBonus sum) =>
        new(
            CapPositive(sum.Str),
            CapPositive(sum.Con),
            CapPositive(sum.Dex),
            CapPositive(sum.Int),
            CapPositive(sum.Men),
            CapPositive(sum.Wit));

    static int CapPositive(int value) =>
        value > MaxPositiveBonusPerStat ? MaxPositiveBonusPerStat : value;
}