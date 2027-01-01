using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>
/// Solo kill one mob and compare observed XP/SP gain to <see cref="AcisNpcRewardOracle"/> (full damage share).
/// </summary>
public sealed class AssertAcisKillRewardBehavior : IQaBehavior
{
    public const long FullDamageShare = 100;

    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "assert_acis_kill_reward";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int npcTemplateId = ctx.CurrentStep?.FightNpcTemplateId
            ?? ctx.Scenario.FightNpcTemplateId
            ?? throw new InvalidOperationException("assert_acis_kill_reward requires fightNpcTemplateId");

        var log = ctx.Bot.ObservationLog;
        var vitalsReady = await QaObservationWaits.WaitForSelfVitalsAsync(ctx.Bot, ctx.CommandBudget, ct);
        if (vitalsReady is not QaActionResult.Ok)
            return vitalsReady;

        int levelBefore = log.Tracker.SelfLevel;
        long expBefore = log.Tracker.SelfExp;
        int spBefore = log.Tracker.SelfSp;
        int killsBefore = log.Tracker.KillsBySelf;

        var rates = QaZoneRates.FromEnvironment();
        var oracle = new AcisNpcRewardOracle(AcisClassSkillOracle.FindRepoRoot(), rates.RateXp, rates.RateSp);
        var fight = new FightNpcBehavior();
        var priorStep = ctx.CurrentStep;
        ctx.CurrentStep = new QaScenarioStep { FightNpcTemplateId = npcTemplateId };
        QaActionResult fightResult;
        try
        {
            fightResult = await fight.ExecuteAsync(ctx, ct);
        }
        finally
        {
            ctx.CurrentStep = priorStep;
        }

        if (fightResult is QaActionResult.Refused)
            return fightResult;

        var rewardPackets = await QaObservationWaits.WaitForKillExpDeltaAsync(
            ctx.Bot,
            expBefore,
            spBefore,
            killsBefore,
            ctx.CommandBudget,
            ct);
        if (rewardPackets is not QaActionResult.Ok)
            return rewardPackets;

        var after = log.Tracker;
        long observedExp = after.SelfExp - expBefore;
        int observedSp = after.SelfSp - spBefore;
        if (observedExp < 0)
        {
            return new QaActionResult.Refused(
                "exp_regressed",
                $"observed exp {expBefore}->{after.SelfExp} after solo kill on npc {npcTemplateId}");
        }

        if (!oracle.MatchesObservedKillReward(
                npcTemplateId,
                levelBefore,
                FullDamageShare,
                FullDamageShare,
                observedExp,
                observedSp,
                out string? mismatch))
        {
            return new QaActionResult.Refused("acis_kill_reward_mismatch", mismatch ?? "xp/sp mismatch");
        }

        ctx.ProgressCounter++;
        ctx.Ledger.Note(
            QaInventoryChangeCause.Loot,
            $"aCis kill reward ok npc={npcTemplateId} +{observedExp}xp +{observedSp}sp");
        string levelNote = after.SelfLevel != levelBefore
            ? $" (level {levelBefore}->{after.SelfLevel})"
            : "";
        return new QaActionResult.Ok(
            $"kill reward matches aCis for npc {npcTemplateId}: +{observedExp} xp, +{observedSp} sp{levelNote}");
    }
}