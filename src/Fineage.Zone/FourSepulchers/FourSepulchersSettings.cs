namespace Fineage.Zone.FourSepulchers;

/// <summary>aCis Interlude C6 Four Sepulchers hourly cycle (#1734 PR10). Injectable for tests.</summary>
public sealed class FourSepulchersSettings
{
    public const int DefaultEntryMinutes = 5;
    public const int DefaultAttackMinutes = 50;
    public const int DefaultCooldownMinutes = 5;
    public const int DefaultMinPartyMembers = 4;
    public const int PartyEntryRadius = 700;
    public const int EntryTeleportJitter = 80;
    public const int GateAutoCloseMs = 10_000;

    public int EntryMinutes { get; init; } = DefaultEntryMinutes;
    public int AttackMinutes { get; init; } = DefaultAttackMinutes;
    public int CooldownMinutes { get; init; } = DefaultCooldownMinutes;
    public int MinPartyMembers { get; init; } = DefaultMinPartyMembers;

    public static FourSepulchersSettings Default { get; } = new();

    internal void Validate()
    {
        if (EntryMinutes is < 1 or > 59)
            throw new InvalidOperationException($"four-sepulchers EntryMinutes={EntryMinutes} must be 1..59");
        if (AttackMinutes is < 1 or > 59)
            throw new InvalidOperationException($"four-sepulchers AttackMinutes={AttackMinutes} must be 1..59");
        if (CooldownMinutes is < 1 or > 59)
            throw new InvalidOperationException($"four-sepulchers CooldownMinutes={CooldownMinutes} must be 1..59");
        int total = EntryMinutes + AttackMinutes + CooldownMinutes;
        if (total != 60)
            throw new InvalidOperationException(
                $"four-sepulchers phase minutes must sum to 60 (got {total})");
        if (MinPartyMembers is < 1 or > 9)
            throw new InvalidOperationException($"four-sepulchers MinPartyMembers={MinPartyMembers} must be 1..9");
    }
}