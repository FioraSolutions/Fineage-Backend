namespace Fineage.Accounts;

/// <summary>Async-scoped hooks for Postgres integration tests (safe under parallel xunit and async continuations).</summary>
internal static class PostgresPersistenceTestHooks
{
    internal static readonly AsyncLocal<int?> TestFailCastleInsertAfterCount = new();

    internal static readonly AsyncLocal<bool> TestFailClanUpsert = new();
}