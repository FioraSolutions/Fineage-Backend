namespace Fineage.Game;

/// <summary>
/// Modifiers for aCis <c>L2PcInstance.deathPenalty</c> exp loss (festival / siege / clan war / karma / PvP-zone skips).
/// </summary>
public readonly record struct DeathExpLossContext(
    bool InPvpZone = false,
    bool InsideSiegeZone = false,
    bool VictimSiegeParticipant = false,
    bool FestivalParticipant = false,
    bool ClanWarEitherSide = false,
    bool KillerIsPlayer = false,
    bool KillerIsSiegeGuard = false,
    int VictimKarma = 0,
    double KarmaExpLostRate = AcisDeathExpDefaults.RateKarmaExpLost)
{
    /// <summary>aCis: no exp loss in arena when killed by a player; siege participants skip loss from players and siege guards.</summary>
    public bool SuppressesExpLoss()
    {
        if (!InPvpZone)
            return false;
        if (InsideSiegeZone)
            return VictimSiegeParticipant && (KillerIsPlayer || KillerIsSiegeGuard);
        return KillerIsPlayer;
    }

    /// <summary>Applies karma rate and festival / war / siege ÷4 to the level-tier base percent.</summary>
    public double ModifyPercent(double basePercent)
    {
        double percent = basePercent;
        if (VictimKarma > 0)
            percent *= KarmaExpLostRate;
        if (FestivalParticipant || ClanWarEitherSide || InsideSiegeZone)
            percent /= AcisDeathExpDefaults.WarSiegeFestivalDivisor;
        return percent;
    }
}