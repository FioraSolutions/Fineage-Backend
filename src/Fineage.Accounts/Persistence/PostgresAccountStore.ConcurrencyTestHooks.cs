namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    /// <summary>Test-only barriers for deterministic concurrency tests (integration assembly).</summary>
    internal static class ConcurrencyTestHooks
    {
        internal static Action? ReplaceAfterSqlCommitBeforeApply;
        internal static Action? ReserveAfterSqlCommitBeforeMemorySync;
        internal static Action? TryAddCharacterAfterMemoryBeforeSqlCommit;
    }
}