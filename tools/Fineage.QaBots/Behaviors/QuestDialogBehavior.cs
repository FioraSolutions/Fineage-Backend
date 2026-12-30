using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class QuestDialogBehavior : IQaBehavior
{
    public string Name => "quest_dialog";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var step = ctx.CurrentStep ?? throw new InvalidOperationException("quest_dialog requires step params");
        if (step.NpcTemplateId is not int npc || step.QuestId is not int quest)
        {
            return new QaActionResult.Refused(
                "bad_scenario",
                "quest_dialog step requires npcTemplateId and questId");
        }

        var result = await ctx.Channel.QuestDialogAsync(
            npc,
            quest,
            step.ExpectCond,
            step.ExpectItemId,
            step.LinkLabelContains,
            ctx.CommandBudget,
            ct);
        if (result is QaActionResult.Ok)
        {
            ctx.ProgressCounter++;
            ctx.Ledger.Note(
                QaInventoryChangeCause.Quest,
                step.ExpectCond is int c ? $"quest {quest} cond>={c}" : $"quest {quest} dialog");
        }

        return result;
    }
}