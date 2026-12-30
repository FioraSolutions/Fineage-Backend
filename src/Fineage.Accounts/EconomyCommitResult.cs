namespace Fineage.Accounts;

/// <summary>
/// Outcome of a durable economy commit. Fence supersession abandons the batch without restoring superseded bags (#1576).
/// </summary>
public sealed class EconomyCommitResult
{
    public static EconomyCommitResult Ok { get; } = new(true, []);

    EconomyCommitResult(bool written, IReadOnlyList<int> supersededCharacterIds)
    {
        Written = written;
        SupersededCharacterIds = supersededCharacterIds;
    }

    public bool Written { get; }

    /// <summary>
    /// Characters whose captured fence no longer matched inside the commit transaction. Nothing was written for the batch.
    /// </summary>
    public IReadOnlyList<int> SupersededCharacterIds { get; }

    public static EconomyCommitResult FenceSuperseded(IReadOnlyList<int> characterIds) =>
        new(false, characterIds);
}