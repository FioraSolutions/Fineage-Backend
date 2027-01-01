using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public static class QaDirectorTriggerPolicy
{
    public static readonly TimeSpan MinCooldownPerBot = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan PeriodicFallbackInterval = TimeSpan.FromMinutes(5);

    public static bool ShouldRequestGoal(
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        BotPerceptionSnapshot perception,
        DateTimeOffset now,
        out QaDirectorTrigger trigger,
        out string detail)
    {
        trigger = QaDirectorTrigger.None;
        detail = "";

        if (state.DirectorLastCallUtc != default
            && now - state.DirectorLastCallUtc < MinCooldownPerBot)
        {
            return false;
        }

        if (state.DirectorSliceStallSignal)
        {
            trigger = QaDirectorTrigger.StuckSliceStall;
            detail = "slice_zero_progress";
            return true;
        }

        if (state.DirectorLastCallUtc != default && snap.Level > state.DirectorLastLevel)
        {
            trigger = QaDirectorTrigger.LevelUp;
            detail = $"level {state.DirectorLastLevel} -> {snap.Level}";
            return true;
        }

        if (QaAutonomousBrainPolicy.IsPlayerDead(snap)
            || state.DeathRecoveryPhase == QaDeathRecoveryPhase.AwaitingRespawn)
        {
            trigger = QaDirectorTrigger.DeathRespawn;
            detail = "death_or_respawn";
            return true;
        }

        if (snap.Inventory.Bag.Count >= config.MaxInventoryBagSlots)
        {
            trigger = QaDirectorTrigger.BagFull;
            detail = $"bag_slots={snap.Inventory.Bag.Count}";
            return true;
        }

        int shots = perception.Self.Shots;
        if (shots < config.MinShotStack)
        {
            trigger = QaDirectorTrigger.OutOfShots;
            detail = $"shots={shots}";
            return true;
        }

        if (state.DirectorGoalCompleted)
        {
            trigger = QaDirectorTrigger.CompletedGoal;
            detail = "prior_goal_completed";
            return true;
        }

        int regionHash = ComputeRegionHash(snap, perception);
        if (state.DirectorLastCallUtc != default && regionHash != state.DirectorRegionHash)
        {
            trigger = QaDirectorTrigger.ZoneTownChange;
            detail = "region_changed";
            return true;
        }

        DateTimeOffset periodicAnchor = state.DirectorLastPeriodicUtc != default
            ? state.DirectorLastPeriodicUtc
            : state.DirectorLastCallUtc;
        if (periodicAnchor == default || now - periodicAnchor >= PeriodicFallbackInterval)
        {
            trigger = QaDirectorTrigger.PeriodicFallback;
            detail = "periodic_5m";
            return true;
        }

        return false;
    }

    public static int ComputeRegionHash(QaWorldSnapshot snap, BotPerceptionSnapshot perception) =>
        HashCode.Combine(
            perception.Place.Region,
            perception.Place.Area,
            snap.X / 5000,
            snap.Y / 5000);
}