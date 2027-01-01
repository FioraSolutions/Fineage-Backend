using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public static class QaDirectorGoalApplicator
{
    public static void Apply(QaBehaviorContext ctx, QaAutonomousBrainPolicyState state, QaDirectorGoal goal, long progressCounter, DateTimeOffset now)
    {
        state.DirectorLastGoal = goal;
        state.DirectorGoalCompleted = false;
        state.DirectorGoalProgressBaseline = progressCounter;
        state.DirectorActiveGoalExpiresUtc = now + QaDirectorService.ActiveGoalTtl;

        switch (goal.Kind)
        {
            case QaDirectorGoalKind.HuntGround:
                if (!string.IsNullOrWhiteSpace(goal.HuntingGroundId))
                {
                    state.DirectorPreferredHuntingGroundId = goal.HuntingGroundId;
                    state.CurrentGroundId = goal.HuntingGroundId;
                }
                break;

            case QaDirectorGoalKind.Merchant:
                state.DirectorMerchantNpcTemplateId = goal.NpcTemplateId;
                if (ctx.CurrentStep is not null && goal.NpcTemplateId is int merchant)
                {
                    ctx.CurrentStep.MerchantNpcTemplateId = merchant;
                    if (goal.BuyListId is int listId)
                        ctx.CurrentStep.BuyListId = listId;
                }
                break;
        }
    }

    public static void MaybeMarkGoalCompleted(QaAutonomousBrainPolicyState state, long progressCounter)
    {
        if (state.DirectorLastGoal is null || state.DirectorGoalCompleted)
            return;

        if (progressCounter > state.DirectorGoalProgressBaseline)
            state.DirectorGoalCompleted = true;
    }

    public static void ExpireActiveGoalIfNeeded(
        QaAutonomousBrainPolicyState state,
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaDirectorRuntimeSettings settings,
        DateTimeOffset now)
    {
        if (state.DirectorLastGoal is null && state.DirectorPreferredHuntingGroundId is null)
            return;

        if (!settings.Enabled)
        {
            ClearDirectorGoal(state);
            return;
        }

        if (state.DirectorActiveGoalExpiresUtc != default && now >= state.DirectorActiveGoalExpiresUtc)
        {
            ClearDirectorGoal(state);
            return;
        }

        if (state.DirectorPreferredHuntingGroundId is string groundId)
        {
            try
            {
                var ground = HuntingGroundSelector.Require(groundId);
                if (snap.Level < ground.MinPlayerLevel || snap.Level > ground.MaxPlayerLevel)
                    ClearDirectorGoal(state);
            }
            catch
            {
                ClearDirectorGoal(state);
            }
        }

        if (state.DirectorSliceStallSignal && state.DirectorStallLatchConsumed)
            ClearDirectorGoal(state);

        if (state.DeathsAtCurrentGround >= 3)
            ClearDirectorGoal(state);
    }

    public static void ClearDirectorGoal(QaAutonomousBrainPolicyState state)
    {
        state.DirectorLastGoal = null;
        state.DirectorPreferredHuntingGroundId = null;
        state.DirectorMerchantNpcTemplateId = null;
        state.DirectorActiveGoalExpiresUtc = default;
        state.DirectorGoalCompleted = false;
    }

    public static string? ResolvePreferredGroundId(QaAutonomousBrainPolicyState state, string? scenarioDefault) =>
        state.DirectorPreferredHuntingGroundId ?? scenarioDefault;
}