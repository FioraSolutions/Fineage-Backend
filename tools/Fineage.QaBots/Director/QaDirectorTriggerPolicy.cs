using Fineage.QaBots.Brain;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Director;

public static class QaDirectorTriggerPolicy
{
    public static readonly TimeSpan MinCooldownPerBot = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan PeriodicFallbackInterval = TimeSpan.FromMinutes(5);

    public static bool TryBuildTrigger(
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

        if (!state.DirectorBaselineRecorded)
            return false;

        if (state.DirectorLastCallUtc != default
            && now - state.DirectorLastCallUtc < MinCooldownPerBot)
        {
            return false;
        }

        if (state.DirectorSliceStallSignal && !state.DirectorStallLatchConsumed)
        {
            trigger = QaDirectorTrigger.StuckSliceStall;
            detail = "slice_zero_progress";
            return true;
        }

        if (state.DirectorLevelUpLatch)
        {
            trigger = QaDirectorTrigger.LevelUp;
            detail = $"level {state.DirectorObservedLevel} -> {snap.Level}";
            return true;
        }

        if (state.DirectorDeathLatch)
        {
            trigger = QaDirectorTrigger.DeathRespawn;
            detail = "death_or_respawn";
            return true;
        }

        if (state.DirectorBagFullLatch)
        {
            trigger = QaDirectorTrigger.BagFull;
            detail = $"bag_slots={snap.Inventory.Bag.Count}";
            return true;
        }

        if (state.DirectorOutOfShotsLatch)
        {
            trigger = QaDirectorTrigger.OutOfShots;
            detail = $"shots={perception.Self.Shots}";
            return true;
        }

        if (state.DirectorGoalCompleted)
        {
            trigger = QaDirectorTrigger.CompletedGoal;
            detail = "prior_goal_completed";
            return true;
        }

        if (state.DirectorRegionChangeLatch)
        {
            trigger = QaDirectorTrigger.ZoneTownChange;
            detail = "region_changed";
            return true;
        }

        DateTimeOffset periodicAnchor = state.DirectorLastPeriodicUtc != default
            ? state.DirectorLastPeriodicUtc
            : state.DirectorLastCallUtc != default
                ? state.DirectorLastCallUtc
                : state.DirectorSessionStartedUtc;
        if (periodicAnchor != default && now - periodicAnchor >= PeriodicFallbackInterval)
        {
            trigger = QaDirectorTrigger.PeriodicFallback;
            detail = "periodic_5m";
            return true;
        }

        return false;
    }

    /// <summary>Record observed world state for transition triggers. Call after <see cref="TryBuildTrigger"/> each tick.</summary>
    public static void SyncObservedState(
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        BotPerceptionSnapshot perception,
        DateTimeOffset now)
    {
        if (!state.DirectorBaselineRecorded)
        {
            PrimeBaseline(snap, config, state, perception, now);
            return;
        }

        bool alive = snap.CurHp > 0 && snap.MaxHp > 0;
        bool wasAlive = state.DirectorObservedAlive;
        if (wasAlive && !alive)
            state.DirectorDeathLatch = true;

        bool bagFull = snap.Inventory.Bag.Count >= config.MaxInventoryBagSlots;
        if (bagFull && !state.DirectorObservedBagFull)
            state.DirectorBagFullLatch = true;
        if (!bagFull)
            state.DirectorBagFullLatch = false;

        bool shotsOk = perception.Self.Shots >= config.MinShotStack;
        if (!shotsOk && state.DirectorObservedShotsAboveMin)
            state.DirectorOutOfShotsLatch = true;
        if (shotsOk)
            state.DirectorOutOfShotsLatch = false;

        if (snap.Level > state.DirectorObservedLevel)
            state.DirectorLevelUpLatch = true;

        int regionHash = ComputeRegionHash(snap, perception);
        if (regionHash != state.DirectorObservedRegionHash)
            state.DirectorRegionChangeLatch = true;

        state.DirectorObservedAlive = alive;
        state.DirectorObservedBagFull = bagFull;
        state.DirectorObservedShotsAboveMin = shotsOk;
    }

    public static void PrimeBaseline(
        QaWorldSnapshot snap,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        BotPerceptionSnapshot perception,
        DateTimeOffset now)
    {
        state.DirectorObservedLevel = snap.Level;
        state.DirectorObservedRegionHash = ComputeRegionHash(snap, perception);
        state.DirectorObservedAlive = snap.CurHp > 0 && snap.MaxHp > 0;
        state.DirectorObservedBagFull = snap.Inventory.Bag.Count >= config.MaxInventoryBagSlots;
        state.DirectorObservedShotsAboveMin = perception.Self.Shots >= config.MinShotStack;
        state.DirectorOutOfShotsLatch = false;
        state.DirectorBagFullLatch = false;
        state.DirectorDeathLatch = false;
        state.DirectorLevelUpLatch = false;
        state.DirectorRegionChangeLatch = false;
        state.DirectorBaselineRecorded = true;
        if (state.DirectorSessionStartedUtc == default)
            state.DirectorSessionStartedUtc = now;
    }

    public static void ConsumeTriggerSideEffects(
        QaAutonomousBrainPolicyState state,
        QaDirectorTrigger trigger,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception,
        DateTimeOffset now)
    {
        if (trigger == QaDirectorTrigger.StuckSliceStall)
        {
            if (state.DirectorLastGoal is not null)
                QaDirectorGoalApplicator.ClearDirectorGoal(state);
            state.DirectorSliceStallSignal = false;
            state.DirectorStallLatchConsumed = false;
        }

        if (trigger == QaDirectorTrigger.CompletedGoal)
            state.DirectorGoalCompleted = false;

        if (trigger == QaDirectorTrigger.OutOfShots)
            state.DirectorOutOfShotsLatch = false;

        if (trigger == QaDirectorTrigger.BagFull)
            state.DirectorBagFullLatch = false;

        if (trigger == QaDirectorTrigger.DeathRespawn)
        {
            state.DirectorDeathLatch = false;
            state.DirectorObservedAlive = snap.CurHp > 0 && snap.MaxHp > 0;
        }

        if (trigger == QaDirectorTrigger.LevelUp)
        {
            state.DirectorLevelUpLatch = false;
            state.DirectorObservedLevel = snap.Level;
        }

        if (trigger == QaDirectorTrigger.ZoneTownChange)
        {
            state.DirectorRegionChangeLatch = false;
            state.DirectorObservedRegionHash = ComputeRegionHash(snap, perception);
        }
    }

    public static int ComputeRegionHash(QaWorldSnapshot snap, BotPerceptionSnapshot perception) =>
        HashCode.Combine(
            perception.Place.Region,
            perception.Place.Area,
            snap.X / 5000,
            snap.Y / 5000);
}