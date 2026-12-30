using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class QaInvariantRunner
{
    readonly IQaInvariant[] _invariants;

    public QaInvariantRunner(params IQaInvariant[] invariants) => _invariants = invariants;

    public static QaInvariantRunner CreateDefault(InventoryPersistenceInvariant inventory) =>
        new(
            new VitalsAndPositionInvariant(),
            new RequestResponseInvariant(),
            new ProgressInvariant(),
            new RejectStormInvariant(),
            inventory);

    public IReadOnlyList<QaInvariantFinding> CheckAll(QaBehaviorContext ctx, QaWorldSnapshot snapshot) =>
        _invariants.SelectMany(i => i.Check(ctx, snapshot, DateTimeOffset.UtcNow)).ToList();
}