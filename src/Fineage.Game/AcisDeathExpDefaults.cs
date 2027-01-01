namespace Fineage.Game;

/// <summary>
/// Pinned aCis Interlude C6 (382 stable) player death exp-bar loss tiers and config defaults.
/// </summary>
/// <remarks>
/// <c>L2PcInstance.deathPenalty</c> — <c>percentLost</c> 7 / 4 / 2 by level band; <c>Config.RATE_KARMA_EXP_LOST</c>
/// when karma is positive; divide by 4 for festival participant, clan war, or siege zone.
/// </remarks>
public static class AcisDeathExpDefaults
{
    public const int TierMidLevel = 40;
    public const int TierHighLevel = 76;

    public const double TierLowPercent = 7.0d;
    public const double TierMidPercent = 4.0d;
    public const double TierHighPercent = 2.0d;

    /// <summary>aCis <c>Config.RATE_KARMA_EXP_LOST</c> default (<c>server.properties RateKarmaExpLost</c>).</summary>
    public const double RateKarmaExpLost = 1.0d;

    /// <summary>Divisor applied when festival, clan war, or inside a siege zone.</summary>
    public const double WarSiegeFestivalDivisor = 4.0d;

    public static double BasePercentForLevel(int level) =>
        level >= TierHighLevel ? TierHighPercent
        : level >= TierMidLevel ? TierMidPercent
        : TierLowPercent;
}