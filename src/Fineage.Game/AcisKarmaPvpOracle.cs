namespace Fineage.Game;

/// <summary>
/// Golden reference for aCis 382 <c>Formulas.calculateKarmaGain</c> / <c>calculateKarmaLost</c> and PvP timings.
/// </summary>
/// <remarks>
/// Source: <c>ref/acis-382-stable/Formulas.java</c> (pinned copy in this repo).
/// <c>pkCount</c> is the PK counter <b>after</b> increment on a player kill
/// (<c>L2PcInstance.onKillUpdatePvPKarma</c> increments <c>pkKills</c> before <c>calculateKarmaGain</c>).
/// </remarks>
public static class AcisKarmaPvpOracle
{
    public static int KarmaGain(int pkCount, bool isSummon)
    {
        int result = 14_400;
        if (pkCount < 100)
            result = (int)(((((pkCount - 1) * 0.5) + 1) * 60) * 4);
        else if (pkCount < 180)
            result = (int)(((((pkCount + 1) * 0.125) + 37.5) * 60) * 4);

        if (isSummon)
            result = ((pkCount & 3) + result) >> 2;

        return result;
    }

    /// <summary>aCis <c>Formulas.calculateKarmaLost(int level, long exp)</c> using the Mobius-compatible karma modifier table.</summary>
    public static int KarmaLost(int level, long exp, KarmaLossCatalog modifiers)
    {
        if (exp <= 0)
            return 0;
        double mod = modifiers.ModifierForLevel(level);
        if (mod <= 0)
            return 0;
        return (int)(exp / mod / AcisPvpKarmaDefaults.KarmaLostDivisor);
    }

    public static int KarmaLostCapped(int karma, int level, long exp, KarmaLossCatalog modifiers)
    {
        if (karma <= 0)
            return 0;
        return Math.Clamp(KarmaLost(level, exp, modifiers), 0, karma);
    }
}