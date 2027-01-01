using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Director;

public static class QaDirectorGoalApplicator
{
    public static void Apply(QaBehaviorContext ctx, QaAutonomousBrainPolicyState state, QaDirectorGoal goal, long progressCounter)
    {
        state.DirectorLastGoal = goal;
        state.DirectorGoalCompleted = false;
        state.DirectorGoalProgressBaseline = progressCounter;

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
                    ctx.CurrentStep.MerchantNpcTemplateId = merchant;
                break;

            case QaDirectorGoalKind.Quest:
                state.DirectorQuestId = goal.QuestId;
                if (ctx.CurrentStep is not null && goal.QuestId is int questId)
                    ctx.CurrentStep.QuestId = questId;
                break;

            case QaDirectorGoalKind.Town:
                state.DirectorTownGatekeeperNpcId = goal.TownGatekeeperNpcId;
                break;

            case QaDirectorGoalKind.Mode:
                state.DirectorModeOverride = goal.Mode;
                break;

            case QaDirectorGoalKind.Idle:
                state.DirectorModeOverride = "idle";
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

    public static string? ResolvePreferredGroundId(QaAutonomousBrainPolicyState state, string? scenarioDefault) =>
        state.DirectorPreferredHuntingGroundId ?? scenarioDefault;
}