using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public static class QaDirectorGoalApplicator
{
    public static void Apply(QaAutonomousBrainPolicyState state, QaDirectorGoal goal, BotPerceptionSnapshot perception, DateTimeOffset now)
    {
        state.DirectorLastGoal = goal;
        state.DirectorGoalCompleted = false;
        state.DirectorGoalShotBaseline = perception.Self.Shots;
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
                state.DirectorMerchantBuyListId = goal.BuyListId;
                break;
        }
    }

    public static void MaybeMarkGoalCompleted(
        QaAutonomousBrainPolicyState state,
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        BotPerceptionSnapshot perception)
    {
        if (state.DirectorLastGoal is null || state.DirectorGoalCompleted)
            return;

        bool complete = state.DirectorLastGoal.Kind switch
        {
            QaDirectorGoalKind.HuntGround => IsHuntDirectorGoalComplete(state, snap),
            QaDirectorGoalKind.Merchant => IsMerchantDirectorGoalComplete(state, config, perception),
            _ => false,
        };

        if (!complete)
            return;

        state.DirectorGoalCompleted = true;
        ClearDirectorGoalOverlay(state);
    }

    static bool IsHuntDirectorGoalComplete(QaAutonomousBrainPolicyState state, QaWorldSnapshot snap)
    {
        if (state.DirectorPreferredHuntingGroundId is not string groundId)
            return false;

        try
        {
            var ground = HuntingGroundSelector.Require(groundId);
            return snap.Level < ground.MinPlayerLevel || snap.Level > ground.MaxPlayerLevel;
        }
        catch
        {
            return true;
        }
    }

    static bool IsMerchantDirectorGoalComplete(
        QaAutonomousBrainPolicyState state,
        QaAutonomousBrainConfig config,
        BotPerceptionSnapshot perception) =>
        perception.Self.Shots >= config.MinShotStack
        || perception.Self.Shots > state.DirectorGoalShotBaseline;

    public static void ExpireActiveGoalIfNeeded(
        QaAutonomousBrainPolicyState state,
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaDirectorRuntimeSettings settings,
        DateTimeOffset now)
    {
        if (state.DirectorLastGoal is null
            && state.DirectorPreferredHuntingGroundId is null
            && state.DirectorMerchantNpcTemplateId is null
            && !state.DirectorGoalCompleted)
        {
            return;
        }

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

        if (state.DeathsAtCurrentGround >= 3)
            ClearDirectorGoal(state);
    }

    public static void ClearDirectorGoal(QaAutonomousBrainPolicyState state)
    {
        ClearDirectorGoalOverlay(state);
        state.DirectorGoalCompleted = false;
    }

    static void ClearDirectorGoalOverlay(QaAutonomousBrainPolicyState state)
    {
        string? directorGround = state.DirectorPreferredHuntingGroundId
            ?? state.DirectorLastGoal?.HuntingGroundId;
        if (directorGround is not null
            && string.Equals(state.CurrentGroundId, directorGround, StringComparison.OrdinalIgnoreCase))
            state.CurrentGroundId = null;

        state.DirectorLastGoal = null;
        state.DirectorPreferredHuntingGroundId = null;
        state.DirectorMerchantNpcTemplateId = null;
        state.DirectorMerchantBuyListId = null;
        state.DirectorActiveGoalExpiresUtc = default;
        state.DirectorGoalShotBaseline = 0;
    }

    public static string? ResolvePreferredGroundId(QaAutonomousBrainPolicyState state, string? scenarioDefault) =>
        state.DirectorPreferredHuntingGroundId ?? scenarioDefault;
}