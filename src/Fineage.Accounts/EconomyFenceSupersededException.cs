namespace Fineage.Accounts;

/// <summary>Thrown from <see cref="IAccountStore.CommitEconomy"/> callbacks when captured fences no longer match inside the transaction.</summary>
public sealed class EconomyFenceSupersededException(IReadOnlyList<int> characterIds) : Exception(
    $"session fence superseded for {characterIds.Count} character(s)")
{
    public IReadOnlyList<int> CharacterIds { get; } = characterIds;
}