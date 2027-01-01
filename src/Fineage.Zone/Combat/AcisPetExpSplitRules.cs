namespace Fineage.Zone.Combat;

/// <summary>
/// aCis 382 <c>PlayerStat.addExpAndSp(long, int, Map)</c> pet share before the owner's portion is applied.
/// Pinned: <c>ref/acis-382-stable/java/PlayerStat-addExpAndSp-excerpt.java</c>.
/// </summary>
public static class AcisPetExpSplitRules
{
    /// <summary>
    /// Splits kill exp/sp between owner and pet. Returns the pet portion; the owner keeps <paramref name="totalExp"/> − pet
    /// (same subtraction as aCis, so the total is exact).
    /// </summary>
    public static (long PetExp, int PetSp) Split(
        int expType,
        double totalExp,
        double totalSp,
        long ownerDamage,
        long petDamage)
    {
        if (totalExp <= 0 && totalSp <= 0)
            return (0, 0);

        long petExp;
        int petSp;
        if (expType == -1)
        {
            if (ownerDamage <= 0 || petDamage <= 0)
                return (0, 0);
            double ratio = (double)petDamage / ownerDamage;
            petExp = (long)(totalExp * ratio);
            petSp = (int)(totalSp * ratio);
        }
        else
        {
            int ownerPct = Math.Min(100, expType);
            petExp = (long)Math.Round(totalExp * (1 - ownerPct / 100d));
            petSp = (int)Math.Round(totalSp * (1 - ownerPct / 100d));
        }

        return (petExp, petSp);
    }
}