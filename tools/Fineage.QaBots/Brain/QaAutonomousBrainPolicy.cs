using Fineage.QaBots.Director;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Brain;

public enum QaAutonomousBrainMode
{
    Respawn,
    Recover,
    ReturnToHunt,
    Rest,
    EnsureSoulshots,
    BuySoulshots,
    NewbieSoulshotQuest,
    ChangeHuntingGround,
    Hunt,
    StopRun,
}

public sealed record QaAutonomousBrainDecision(QaAutonomousBrainMode Mode, string Reason);

public sealed record QaBrainImportantEvent(DateTimeOffset At, string Mode, string Reason);

public enum QaDeathRecoveryPhase
{
    None,
    AwaitingRespawn,
    Recovering,
    Returning,
}

public sealed class QaAutonomousBrainPolicyState
{
    public bool IsResting { get; set; }
    public string? ActiveActionLabel { get; set; }
    public int SliceStartKills { get; set; }
    public long SliceStartExp { get; set; }
    public long SliceStartProgress { get; set; }
    public int SliceStartOutboundFrames { get; set; }
    public QaDeathRecoveryPhase DeathRecoveryPhase { get; set; }
    public int DeathsAtCurrentGround { get; set; }
    public string? CurrentGroundId { get; set; }
    public bool AutoSoulshotEnabled { get; set; }
    public long LastExp { get; set; }
    public int LastShotStack { get; set; }
    public QaAutonomousBrainMode? LastMode { get; set; }
    public int StateSwitchesWithoutProgress { get; set; }
    public DateTimeOffset ResupplyBlockedUntil { get; set; }
    public List<QaBrainImportantEvent> ImportantEvents { get; } = [];

    public DateTimeOffset DirectorLastCallUtc { get; set; }
    public DateTimeOffset DirectorLastPeriodicUtc { get; set; }
    public QaDirectorGoal? DirectorLastGoal { get; set; }
    public int DirectorLastLevel { get; set; }
    public int DirectorRegionHash { get; set; }
    public string? DirectorPreferredHuntingGroundId { get; set; }
    public int? DirectorMerchantNpcTemplateId { get; set; }
    public int? DirectorQuestId { get; set; }
    public int? DirectorTownGatekeeperNpcId { get; set; }
    public string? DirectorModeOverride { get; set; }
    public bool DirectorGoalCompleted { get; set; }
    public long DirectorGoalProgressBaseline { get; set; }
    public bool DirectorSliceStallSignal { get; set; }
    public bool DirectorStallLatchConsumed { get; set; }
    public bool DirectorBaselineRecorded { get; set; }
    public int DirectorObservedLevel { get; set; }
    public int DirectorObservedRegionHash { get; set; }
    public bool DirectorObservedShotsAboveMin { get; set; }
    public bool DirectorObservedBagFull { get; set; }
    public bool DirectorObservedAlive { get; set; }
    public bool DirectorOutOfShotsLatch { get; set; }
    public bool DirectorBagFullLatch { get; set; }
    public bool DirectorDeathLatch { get; set; }
    public DateTimeOffset DirectorActiveGoalExpiresUtc { get; set; }
    public DateTimeOffset DirectorBackoffUntilUtc { get; set; }
    public DateTimeOffset DirectorSessionStartedUtc { get; set; }
    public QaDirectorGoal? DirectorPendingGoal { get; set; }
    public QaPeaceZoneExitProgress PeaceZoneExit { get; } = new();
}

public static class QaResupplyCooldown
{
    public static readonly TimeSpan BuyFailureCooldown = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan BuyActionBudget = TimeSpan.FromSeconds(30);
}

public sealed class QaAutonomousBrainConfig
{
    public string? PreferredHuntingGroundId { get; init; }
    public int TargetLevel { get; init; } = 6;
    public int ShotItemId { get; init; } = 1835;
    public int MinShotStack { get; init; } = 50;
    public int BuyCount { get; init; } = 200;
    public int? MerchantNpcTemplateId { get; init; }
    public int? BuyListId { get; init; }
    public int? BuyItemId { get; init; }
    public int MaxInventoryBagSlots { get; init; } = 80;
    public int MaxDeathsPerGround { get; init; } = 2;
    public int MaxStateSwitchesWithoutProgress { get; init; } = 10;
    public const double DefaultRestStartHpFraction = 0.40;
    public const double DefaultRestStopHpFraction = 0.85;

    public double RestStartHpFraction { get; init; } = DefaultRestStartHpFraction;
    public double RestStopHpFraction { get; init; } = DefaultRestStopHpFraction;
}

public static class QaAutonomousBrainPolicy
{
    public const int PolicySeedMultiplier = 7919;
    public const int PolicySeedOffset = 17;

    public static Random CreatePolicyRng(int scenarioSeed, int botId) =>
        new(scenarioSeed * PolicySeedMultiplier + botId * 31 + PolicySeedOffset);

    public static QaAutonomousBrainDecision Decide(
        QaWorldSnapshot snapshot,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        long requiredBuyAdena,
        out QaActionResult? terminal)
    {
        terminal = null;

        if (snapshot.Level >= config.TargetLevel)
        {
            terminal = new QaActionResult.Ok(
                $"autonomous target level {config.TargetLevel} reached at L{snapshot.Level}");
            return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "target_level_reached");
        }

        HuntingGround ground;
        try
        {
            ground = ResolveGround(snapshot, config, state);
        }
        catch (InvalidOperationException ex)
        {
            terminal = new QaActionResult.ConfigurationError("hunting_ground", ex.Message);
            return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "config_hunting_ground");
        }

        if (state.CurrentGroundId is null)
            state.CurrentGroundId = ground.Id;

        if (IsPlayerDead(snapshot))
        {
            if (state.DeathRecoveryPhase == QaDeathRecoveryPhase.None)
            {
                state.DeathsAtCurrentGround++;
                state.DeathRecoveryPhase = QaDeathRecoveryPhase.AwaitingRespawn;
            }

            if (state.DeathsAtCurrentGround > config.MaxDeathsPerGround)
            {
                string? alternate = FindAlternateGroundId(snapshot, state.CurrentGroundId);
                if (alternate is null)
                {
                    terminal = new QaActionResult.Stopped(
                        "too_many_deaths",
                        $"deaths={state.DeathsAtCurrentGround} at ground {state.CurrentGroundId}");
                    return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "death_cap_no_alternate_ground");
                }

                state.CurrentGroundId = alternate;
                state.DeathsAtCurrentGround = 0;
                state.DeathRecoveryPhase = QaDeathRecoveryPhase.AwaitingRespawn;
                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.ChangeHuntingGround, "death_cap_switch_ground"),
                    snapshot,
                    config,
                    state,
                    QaShotSupply.CountShotStack(snapshot, config),
                    ref terminal);
            }

            QaAutonomousBrainDecision deathDecision = state.DeathRecoveryPhase switch
            {
                QaDeathRecoveryPhase.AwaitingRespawn =>
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.Respawn, "player_dead_respawn"),
                QaDeathRecoveryPhase.Recovering =>
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.Recover, "post_respawn_recover"),
                QaDeathRecoveryPhase.Returning =>
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.ReturnToHunt, "return_to_hunting_ground"),
                _ => new QaAutonomousBrainDecision(QaAutonomousBrainMode.Respawn, "player_dead_respawn"),
            };
            return FinalizeDecision(
                deathDecision,
                snapshot,
                config,
                state,
                QaShotSupply.CountShotStack(snapshot, config),
                ref terminal);
        }

        if (state.DeathRecoveryPhase is QaDeathRecoveryPhase.Recovering or QaDeathRecoveryPhase.Returning)
        {
            QaAutonomousBrainDecision recoveryDecision = state.DeathRecoveryPhase switch
            {
                QaDeathRecoveryPhase.Recovering =>
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.Recover, "post_respawn_recover"),
                QaDeathRecoveryPhase.Returning =>
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.ReturnToHunt, "return_to_hunting_ground"),
                _ => new QaAutonomousBrainDecision(QaAutonomousBrainMode.ReturnToHunt, "return_to_hunting_ground"),
            };

            if (state.DeathRecoveryPhase == QaDeathRecoveryPhase.Returning)
            {
                state.DeathRecoveryPhase = QaDeathRecoveryPhase.None;
                state.AutoSoulshotEnabled = false;
            }

            int shotsDuringRecovery = QaShotSupply.CountShotStack(snapshot, config);
            return FinalizeDecision(recoveryDecision, snapshot, config, state, shotsDuringRecovery, ref terminal);
        }

        double hpFraction = HpFraction(snapshot);
        int shotStack = QaShotSupply.CountShotStack(snapshot, config);

        if (state.IsResting)
        {
            if (hpFraction < config.RestStopHpFraction)
            {
                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.Rest, $"resting hp={hpFraction:P0}"),
                    snapshot,
                    config,
                    state,
                    shotStack,
                    ref terminal);
            }

            state.IsResting = false;
        }
        else if (hpFraction < config.RestStartHpFraction)
        {
            state.IsResting = true;
            return FinalizeDecision(
                new QaAutonomousBrainDecision(QaAutonomousBrainMode.Rest, $"low_hp hp={hpFraction:P0}"),
                snapshot,
                config,
                state,
                shotStack,
                ref terminal);
        }
        if (shotStack < config.MinShotStack)
        {
            bool merchantConfigured =
                config.MerchantNpcTemplateId is not null && config.BuyListId is not null && config.BuyItemId is not null;
            bool canAffordBuy = merchantConfigured && snapshot.Inventory.Adena >= requiredBuyAdena;

            if (canAffordBuy)
            {
                if (state.ResupplyBlockedUntil > DateTimeOffset.UtcNow)
                {
                    state.AutoSoulshotEnabled = false;
                    return FinalizeDecision(
                        new QaAutonomousBrainDecision(QaAutonomousBrainMode.Hunt, "resupply_cooldown"),
                        snapshot,
                        config,
                        state,
                        shotStack,
                        ref terminal);
                }

                if (snapshot.Inventory.Bag.Count >= config.MaxInventoryBagSlots)
                {
                    terminal = new QaActionResult.Stopped(
                        "full_bag",
                        $"bag_slots={snapshot.Inventory.Bag.Count} cap={config.MaxInventoryBagSlots}");
                    return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "full_bag");
                }

                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.BuySoulshots, $"shot_stack={shotStack}"),
                    snapshot,
                    config,
                    state,
                    shotStack,
                    ref terminal);
            }

            if (NewbieShotQuestOracle.ShouldPursueNewbieShotQuest(snapshot, config.MinShotStack))
            {
                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.NewbieSoulshotQuest, $"shot_stack={shotStack}"),
                    snapshot,
                    config,
                    state,
                    shotStack,
                    ref terminal);
            }

            if (!merchantConfigured && shotStack == 0)
            {
                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.Hunt, "farm_without_shots_no_merchant"),
                    snapshot,
                    config,
                    state,
                    shotStack,
                    ref terminal);
            }

            if (!merchantConfigured)
            {
                terminal = new QaActionResult.ConfigurationError(
                    "merchant_supply",
                    "buy soulshots requires merchantNpcTemplateId, buyListId, buyItemId");
                return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "missing_merchant_config");
            }

            state.AutoSoulshotEnabled = false;
            return FinalizeDecision(
                new QaAutonomousBrainDecision(
                    QaAutonomousBrainMode.Hunt,
                    $"farm_without_shots adena={snapshot.Inventory.Adena} need>={requiredBuyAdena}"),
                snapshot,
                config,
                state,
                shotStack,
                ref terminal);
        }

        if (!state.AutoSoulshotEnabled
            && shotStack > 0
            && state.ResupplyBlockedUntil <= DateTimeOffset.UtcNow)
        {
            return FinalizeDecision(
                new QaAutonomousBrainDecision(QaAutonomousBrainMode.EnsureSoulshots, "enable_auto_soulshot"),
                snapshot,
                config,
                state,
                shotStack,
                ref terminal);
        }

        ground = ResolveGround(snapshot, config, state);
        if (snapshot.Level > ground.MaxPlayerLevel + QaStarterVillageOracle.LevelBandTolerance
            || NeedsGroundPromotion(snapshot.Level, state.CurrentGroundId, snapshot))
        {
            string? next = FindAlternateGroundId(snapshot, state.CurrentGroundId)
                           ?? HuntingGroundSelector.SelectForPosition(snapshot.X, snapshot.Y, snapshot.Z, snapshot.Level, null).Id;
            if (!string.Equals(next, state.CurrentGroundId, StringComparison.OrdinalIgnoreCase))
            {
                state.CurrentGroundId = next;
                state.DeathsAtCurrentGround = 0;
                return FinalizeDecision(
                    new QaAutonomousBrainDecision(QaAutonomousBrainMode.ChangeHuntingGround, $"level_{snapshot.Level}_promote"),
                    snapshot,
                    config,
                    state,
                    shotStack,
                    ref terminal);
            }
        }

        return FinalizeDecision(
            new QaAutonomousBrainDecision(QaAutonomousBrainMode.Hunt, $"grind_{state.CurrentGroundId}"),
            snapshot,
            config,
            state,
            shotStack,
            ref terminal);
    }

    static QaAutonomousBrainDecision FinalizeDecision(
        QaAutonomousBrainDecision decision,
        QaWorldSnapshot snapshot,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        int shotStack,
        ref QaActionResult? terminal)
    {
        if (decision.Mode == QaAutonomousBrainMode.StopRun)
            return decision;
        return AfterLoopGuard(decision, snapshot, config, state, shotStack, ref terminal);
    }

    static QaAutonomousBrainDecision AfterLoopGuard(
        QaAutonomousBrainDecision decision,
        QaWorldSnapshot snapshot,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state,
        int shotStack,
        ref QaActionResult? terminal)
    {
        bool progress = snapshot.Exp > state.LastExp || shotStack < state.LastShotStack;
        if (progress)
        {
            state.LastExp = snapshot.Exp;
            state.LastShotStack = shotStack;
            state.StateSwitchesWithoutProgress = 0;
        }
        else if (state.LastMode.HasValue && state.LastMode.Value != decision.Mode)
            state.StateSwitchesWithoutProgress++;

        state.LastMode = decision.Mode;

        if (state.StateSwitchesWithoutProgress >= config.MaxStateSwitchesWithoutProgress)
        {
            terminal = new QaActionResult.Stopped(
                "decision_loop",
                $"state switches without xp/item progress={state.StateSwitchesWithoutProgress}");
            return new QaAutonomousBrainDecision(QaAutonomousBrainMode.StopRun, "endless_loop_detected");
        }

        return decision;
    }

    public static void RecordDecision(QaAutonomousBrainPolicyState state, QaAutonomousBrainDecision decision)
    {
        state.ImportantEvents.Add(
            new QaBrainImportantEvent(DateTimeOffset.UtcNow, decision.Mode.ToString(), decision.Reason));
    }

    public static bool IsPlayerDead(QaWorldSnapshot snapshot) => snapshot.MaxHp > 0 && snapshot.CurHp <= 0;

    public static double HpFraction(QaWorldSnapshot snapshot) =>
        snapshot.MaxHp <= 0 ? 1.0 : (double)snapshot.CurHp / snapshot.MaxHp;

    public static int CountItem(QaWorldSnapshot snapshot, int itemId) =>
        snapshot.Inventory.Bag.Concat(snapshot.Inventory.Equipped)
            .Where(e => e.ItemId == itemId)
            .Sum(e => e.Count);

    static HuntingGround ResolveGround(
        QaWorldSnapshot snapshot,
        QaAutonomousBrainConfig config,
        QaAutonomousBrainPolicyState state) =>
        HuntingGroundSelector.SelectForPosition(
            snapshot.X,
            snapshot.Y,
            snapshot.Z,
            snapshot.Level,
            state.CurrentGroundId ?? config.PreferredHuntingGroundId);

    static bool NeedsGroundPromotion(int level, string? currentGroundId, QaWorldSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(currentGroundId))
            return false;
        var ground = HuntingGroundSelector.Require(currentGroundId);
        if (level <= ground.MaxPlayerLevel + QaStarterVillageOracle.LevelBandTolerance)
            return false;
        string? village = QaStarterVillageOracle.ResolveStarterVillage(snapshot.X, snapshot.Y, snapshot.Z);
        if (village is not null
            && string.Equals(ground.StarterVillage, village, StringComparison.OrdinalIgnoreCase))
            return false;
        return level > ground.MaxPlayerLevel;
    }

    static string? FindAlternateGroundId(QaWorldSnapshot snapshot, string? currentGroundId)
    {
        string? village = QaStarterVillageOracle.ResolveStarterVillage(snapshot.X, snapshot.Y, snapshot.Z);
        int levelSlack = village is not null ? QaStarterVillageOracle.LevelBandTolerance : 0;
        HuntingGround? pick = null;
        IEnumerable<HuntingGround> pool = village is not null
            ? QaStarterVillageOracle.GroundsInRegion(village, snapshot.Level, levelSlack)
            : HuntingGroundCatalog.All.Where(g => QaStarterVillageOracle.LevelMatchesBand(g, snapshot.Level, levelSlack));

        foreach (var ground in pool)
        {
            if (string.Equals(ground.Id, currentGroundId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (pick is null || ground.MaxPlayerLevel < pick.Value.MaxPlayerLevel)
                pick = ground;
        }

        return pick?.Id;
    }
}