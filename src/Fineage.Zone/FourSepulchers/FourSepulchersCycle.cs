namespace Fineage.Zone.FourSepulchers;

public enum FourSepulchersPhase
{
    Entry,
    Attack,
    Cooldown
}

/// <summary>Top-of-hour cycle: entry (:00–:04), attack (:05–:54), cooldown (:55–:59) with injectable durations.</summary>
public static class FourSepulchersCycle
{
    public static FourSepulchersPhase PhaseAt(int minuteOfHour, FourSepulchersSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        int m = minuteOfHour % 60;
        if (m < settings.EntryMinutes)
            return FourSepulchersPhase.Entry;
        if (m < settings.EntryMinutes + settings.AttackMinutes)
            return FourSepulchersPhase.Attack;
        return FourSepulchersPhase.Cooldown;
    }

    public static FourSepulchersPhase PhaseAt(DateTimeOffset wallUtc, FourSepulchersSettings settings) =>
        PhaseAt(wallUtc.Minute, settings);

    /// <summary>aCis shadow-of-Halisha layout index from the wall clock hour.</summary>
    public static int ShadowLayoutIndex(DateTimeOffset wallUtc) => wallUtc.Hour % 4;
}