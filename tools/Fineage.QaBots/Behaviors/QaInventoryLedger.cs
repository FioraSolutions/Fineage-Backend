using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public enum QaInventoryChangeCause
{
    Unknown,
    Loot,
    Quest,
    UseItem,
    Shop,
    Initial,
    RelogVerified
}

public sealed class QaInventoryLedger
{
    public sealed record Change(QaInventoryChangeCause Cause, string Detail, DateTimeOffset At);

    readonly List<Change> _changes = [];

    public IReadOnlyList<Change> Changes => _changes;

    public void Note(QaInventoryChangeCause cause, string detail)
    {
        _changes.Add(new Change(cause, detail, DateTimeOffset.UtcNow));
    }

    public bool HasKnownCauseSince(DateTimeOffset since) =>
        _changes.Any(c => c.At >= since && c.Cause != QaInventoryChangeCause.Unknown);
}