namespace Fineage.Accounts;

/// <summary>
/// Lobby character policy. Default matches aCis Interlude C6: seven-day pending delete before purge.
/// Set <c>FINEAGE_DELETE_CHAR_AFTER_DAYS</c> to <c>0</c> for immediate hard delete (non-retail).
/// </summary>
public static class CharacterRules
{
    public const int DefaultDeleteAfterDays = 7;

    public static int DeleteAfterDays =>
        ReadInt("FINEAGE_DELETE_CHAR_AFTER_DAYS", DefaultDeleteAfterDays, min: 0, max: 3650);

    static int ReadInt(string name, int fallback, int min, int max)
    {
        string? text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(text) || !int.TryParse(text, out int value))
            return fallback;
        return Math.Clamp(value, min, max);
    }
}

public sealed record CharacterDeleteOutcome(
    int Slot,
    int CharacterId,
    bool HardDeleted,
    IReadOnlyList<CharacterRecord> Roster);