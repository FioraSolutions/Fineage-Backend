using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class InventoryPersistenceInvariant : IQaInvariant
{
    readonly Dictionary<int, (QaWorldSnapshot Baseline, DateTimeOffset BaselineAt)> _perBot = [];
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

        int botId = ctx.Bot.BotId;
        if (!_perBot.TryGetValue(botId, out var tracked))
        {
            _perBot[botId] = (snapshot, now);
            yield break;
        }

        var (baseline, baselineAt) = tracked;
        bool bagChanged = BagOrAdenaChanged(baseline, snapshot);
        bool levelChanged = baseline.Level != snapshot.Level;
        if ((bagChanged || levelChanged) && !ctx.Ledger.HasKnownCauseSince(baselineAt))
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
            _perBot[botId] = (snapshot, now);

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