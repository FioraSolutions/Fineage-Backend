namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    /// <inheritdoc />
    public IReadOnlyList<CharacterRecord> ListCharactersReadOnly(string account)
    {
        using var conn = OpenReadConnection();
        return OrderRosterRows(NormalizedStoreReader.ListByAccount(conn, account));
    }

    /// <inheritdoc />
    public CharacterRecord? FindCharacterReadOnly(string account, int characterId)
    {
        using var conn = OpenReadConnection();
        return NormalizedStoreReader.TryLoadById(conn, account, characterId);
    }
}