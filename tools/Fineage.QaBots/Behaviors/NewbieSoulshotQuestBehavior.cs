using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>One step of the Mobius CT0 newbie shot tutorial (Q999 gremlin gem + helpers / GM / guide).</summary>
public sealed class NewbieSoulshotQuestBehavior : IQaBehavior
{
    public string Name => "newbie_soulshot_quest";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException($"{Name} requires QaActionChannel");
        QaWorldSnapshot snap = await channel.ObserveAsync(ct);
        NewbieShotQuestStep step = NewbieShotQuestOracle.NextStep(snap);
        ctx.AutonomousState.ActiveActionLabel = $"newbie_{step.Action}";
        if (step.Action == NewbieShotQuestAction.TalkNewbieHelper && step.Reason == "none")
            return new QaActionResult.Ok("newbie shot quest not applicable");

        return step.Action switch
        {
            NewbieShotQuestAction.HuntGremlin => await HuntGremlinAsync(ctx, step.FightNpcTemplateId, ct),
            NewbieShotQuestAction.TalkGrandMaster => await TalkGrandMasterAsync(channel, snap, step, ctx, ct),
            NewbieShotQuestAction.TalkNewbieGuide => await TalkGuideAsync(channel, step, ctx, ct),
            NewbieShotQuestAction.TalkNewbieHelper => await TalkHelperAsync(channel, snap, step, ctx, ct),
            _ => new QaActionResult.Refused("bad_step", $"unknown newbie quest action {step.Action}"),
        };
    }

    static async Task<QaActionResult> HuntGremlinAsync(QaBehaviorContext ctx, int mobTemplateId, CancellationToken ct)
    {
        var fight = new FightNpcBehavior();
        var prior = ctx.CurrentStep;
        ctx.CurrentStep = new Scenarios.QaScenarioStep { FightNpcTemplateId = mobTemplateId };
        try
        {
            return await fight.ExecuteAsync(ctx, ct);
        }
        finally
        {
            ctx.CurrentStep = prior;
        }
    }

    static async Task<QaActionResult> TalkHelperAsync(
        QaActionChannel channel,
        QaWorldSnapshot snap,
        NewbieShotQuestStep step,
        QaBehaviorContext ctx,
        CancellationToken ct)
    {
        int? watch = QaShotInventory.CountItem(snap, NewbieShotQuestOracle.BlueGemItemId) > 0
            ? NewbieShotQuestOracle.NoviceSoulshotItemId
            : null;
        if (NewbieShotQuestOracle.IsMageBaseClass(snap.ClassId))
            watch = NewbieShotQuestOracle.NoviceSpiritshotItemId;
        var result = await channel.NpcFirstTalkAsync(step.NpcTemplateId, watch, ctx.EffectiveCommandBudget, ct);
        if (result is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return result;
    }

    static async Task<QaActionResult> TalkGrandMasterAsync(
        QaActionChannel channel,
        QaWorldSnapshot snap,
        NewbieShotQuestStep step,
        QaBehaviorContext ctx,
        CancellationToken ct)
    {
        int shotItem = NewbieShotQuestOracle.IsMageBaseClass(snap.ClassId)
            ? NewbieShotQuestOracle.NoviceSpiritshotItemId
            : NewbieShotQuestOracle.NoviceSoulshotItemId;
        var dialog = await channel.QuestDialogAsync(
            step.NpcTemplateId,
            NewbieShotQuestOracle.T0QuestId,
            expectCond: null,
            expectItemId: shotItem,
            linkLabelContains: null,
            ctx.EffectiveCommandBudget,
            ct);
        if (dialog is QaActionResult.Ok)
        {
            ctx.ProgressCounter++;
            return dialog;
        }

        if (step.BypassCommand is string bypass)
        {
            var bypassed = await channel.NpcBypassAsync(
                step.NpcTemplateId,
                bypass,
                shotItem,
                ctx.EffectiveCommandBudget,
                ct);
            if (bypassed is QaActionResult.Ok)
                ctx.ProgressCounter++;
            return bypassed;
        }

        return dialog;
    }

    static async Task<QaActionResult> TalkGuideAsync(
        QaActionChannel channel,
        NewbieShotQuestStep step,
        QaBehaviorContext ctx,
        CancellationToken ct)
    {
        var result = await channel.NpcFirstTalkAsync(
            step.NpcTemplateId,
            NewbieShotQuestOracle.NewbieTravelTokenItemId,
            ctx.EffectiveCommandBudget,
            ct);
        if (result is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return result;
    }
}