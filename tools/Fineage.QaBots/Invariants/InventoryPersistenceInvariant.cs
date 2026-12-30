using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class InventoryPersistenceInvariant : IQaInvariant
{
    QaWorldSnapshot? _baseline;
    DateTimeOffset _baselineAt;
    long _ledgerViolations;

    public string Name => "InventoryPersistenceInvariant";

    public void SetLedgerViolations(long count) => _ledgerViolations = count;

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        if (_ledgerViolations > 0)
        {
            yield return new QaInvariantFinding(
                Name,
                "ledger_invariant",
                $"fineage_ledger_invariant_violations_total={_ledgerViolations}",
                ctx.Bot.BotId,
                ctx.CurrentStepId,
                ctx.CurrentQuestIdForReport,
                false,
                now);
        }

        if (_baseline is null)
        {
            _baseline = snapshot;
            _baselineAt = now;
            yield break;
        }

        bool bagChanged = BagOrAdenaChanged(_baseline, snapshot);
        bool levelChanged = _baseline.Level != snapshot.Level;
        if ((bagChanged || levelChanged) && !ctx.Ledger.HasKnownCauseSince(_baselineAt))
        {
            yield return new QaInvariantFinding(
                Name,
                "unknown_inventory_delta",
                "bag/adena/level changed without recorded loot/use/quest cause",
                ctx.Bot.BotId,
                ctx.CurrentStepId,
                ctx.CurrentQuestIdForReport,
                false,
                now);
        }

        if (bagChanged || levelChanged)
        {
            _baseline = snapshot;
            _baselineAt = now;
        }

        if (ctx.PreRelogSnapshot is not null && ctx.CurrentStepId == "assert_persisted")
        {
            if (!InventoryPersistence.Match(ctx.PreRelogSnapshot, snapshot, out string? detail))
            {
                yield return new QaInvariantFinding(
                    Name,
                    "relog_persistence",
                    detail ?? "mismatch after relog",
                    ctx.Bot.BotId,
                    ctx.CurrentStepId,
                    ctx.CurrentQuestIdForReport,
                    false,
                    now);
            }
        }
    }

    static bool BagOrAdenaChanged(QaWorldSnapshot before, QaWorldSnapshot after) =>
        before.Inventory.Adena != after.Inventory.Adena ||
        !string.Equals(
            string.Join(",", before.Inventory.Bag.Select(b => b.ItemId)),
            string.Join(",", after.Inventory.Bag.Select(b => b.ItemId)),
            StringComparison.Ordinal);
}