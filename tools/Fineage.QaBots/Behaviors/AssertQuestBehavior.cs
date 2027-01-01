using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class AssertQuestBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "assert_quest";

    public Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var step = ctx.CurrentStep ?? throw new InvalidOperationException("assert_quest requires step params");
        if (step.QuestId is not int quest)
            return Task.FromResult<QaActionResult>(new QaActionResult.Refused("bad_scenario", "assert_quest requires questId"));

        var snap = QaWorldProjector.Project(ctx.Bot);
        var row = snap.ActiveQuests.FirstOrDefault(q => q.QuestId == quest);
        if (row == null && step.ExpectItemId is null)
            return Task.FromResult<QaActionResult>(new QaActionResult.Refused("quest_missing", $"quest {quest} not in journal"));

        if (row != null && step.ExpectCond is int cond && row.Cond < cond)
        {
            return Task.FromResult<QaActionResult>(
                new QaActionResult.Refused("quest_stall", $"quest {quest} cond {row.Cond} < expected {cond}"));
        }

        if (step.ExpectItemId is int item)
        {
            bool has = snap.Inventory.Bag.Any(e => e.ItemId == item) ||
                       snap.Inventory.Equipped.Any(e => e.ItemId == item);
            if (!has)
            {
                return Task.FromResult<QaActionResult>(
                    new QaActionResult.Refused("quest_item_missing", $"expected quest item {item} in inventory"));
            }
        }

        ctx.ProgressCounter++;
        return Task.FromResult<QaActionResult>(new QaActionResult.Ok("quest assertions passed"));
    }
}