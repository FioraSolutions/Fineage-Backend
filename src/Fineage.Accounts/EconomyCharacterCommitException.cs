namespace Fineage.Accounts;

/// <summary>Thrown when a durable economy bag write fails for a specific character (#1581).</summary>
public sealed class EconomyCharacterCommitException(int characterId, string message)
    : Exception(message)
{
    public int CharacterId { get; } = characterId;
}