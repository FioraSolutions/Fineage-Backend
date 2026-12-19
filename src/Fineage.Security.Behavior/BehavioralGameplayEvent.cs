namespace Fineage.Security.Behavior;

/// <summary>One authoritative gameplay signal for behavioral analysis. Immutable and bounded.</summary>
public readonly record struct BehavioralGameplayEvent(
    int SchemaVersion,
    long UnixMilliseconds,
    int CharacterObjectId,
    string? Account,
    BehavioralGameplayEventKind Kind,
    int X,
    int Y,
    int Z,
    int AuxObjectId,
    string? MapId)
{
    public static BehavioralGameplayEvent Create(
        long unixMilliseconds,
        int characterObjectId,
        string? account,
        BehavioralGameplayEventKind kind,
        int x,
        int y,
        int z,
        int auxObjectId = 0,
        string? mapId = null)
    {
        if (characterObjectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(characterObjectId));
        if (unixMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(unixMilliseconds));
        account = NormalizeBounded(account, BehavioralEventSchema.MaxAccountLength, nameof(account));
        mapId = NormalizeBounded(mapId, BehavioralEventSchema.MaxMapIdLength, nameof(mapId));
        return new BehavioralGameplayEvent(
            BehavioralEventSchema.CurrentVersion,
            unixMilliseconds,
            characterObjectId,
            account,
            kind,
            x,
            y,
            z,
            auxObjectId,
            mapId);
    }

    static string? NormalizeBounded(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        if (value.Length > maxLength)
            throw new ArgumentException($"Value exceeds {maxLength} characters.", paramName);
        return value;
    }
}