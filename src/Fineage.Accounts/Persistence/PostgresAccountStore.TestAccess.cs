namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    /// <summary>In-memory inventory length for integration tests (public <see cref="FindById"/> reads committed SQL).</summary>
    internal int TestMemoryInventoryItemCount(string account, int characterId)
    {
        var record = _inner.FindById(account, characterId);
        return record?.Items?.Count ?? -1;
    }

    internal int TestMemoryCharacterCount(string account) =>
        _inner.ListCharacterIdsForAccount(account).Count;

    internal bool TestMemoryAccountExists(string account) => _inner.AccountExists(account);
}