namespace Fineage.Accounts;

public sealed record CharacterRestoreOutcome(
    int Slot,
    int CharacterId,
    IReadOnlyList<CharacterRecord> Characters);