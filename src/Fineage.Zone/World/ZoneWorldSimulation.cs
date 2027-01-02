using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Fineage.Protocol.Telemetry;
using Fineage.Zone.Bosses;
using Fineage.Zone.DimensionalRift;
using Fineage.Zone.Clan;
using Fineage.Zone.Fishing;
using Fineage.Zone.Lottery;
using Fineage.Zone.MonsterRace;
using Fineage.Zone.Manor;
using Fineage.Zone.Olympiad;
using Fineage.Zone.Party;
using Fineage.Zone.Punishment;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.Siege;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>
/// The zone tick pipeline as a <see cref="RegionTickScheduler"/>: combat runs every step; regen and abnormals run per
/// region at period <see cref="ZoneSimulationSettings.SlowPeriodTicks"/>; the remaining systems are world stages in
/// the order the loops always ran them. See <c>docs/architecture/zone-simulation.md</c> for the migration plan.
/// </summary>
public sealed partial class ZoneWorld
{
    readonly ulong _simulationSeed;
    SimulationClock _simulationClock;
    IRegionPartition _regions;
    ISimulationObserver _simulationObserver;
    RegionTickScheduler _simulationTicks;
    IRegionStage _regenPlayersStage;
    IRegionStage _regenNpcsStage;
    IRegionStage _abnormalsStage;
    IRegionStage _aggressionStage;
    IRegionStage _randomWalkStage;
    IRegionStage _playerMovementStage;
    IRegionStage _npcMovementStage;
    IRegionStage _pendingHitStage;
    IRegionStage _autoAttackStage;
    IRegionStage _mobAttackStage;

    internal RegionTickScheduler SimulationTicks => _simulationTicks;

    /// <summary>Seed of every random stream in this world; log it to replay a run (<c>FINEAGE_ZONE_SEED</c>).</summary>
    public ulong SimulationSeed => _simulationSeed;

    /// <summary>
    /// Simulation time for rules: the tick time inside a step (commands included); outside one (session enter and
    /// leave, read-only snapshots) the wall clock.
    /// </summary>
    long NowUnixMs() => _simulationClock.NowUnixMs();

    /// <summary>Wall calendar sample (game day/night, ClientSetTime); pinned per simulation step like <see cref="NowUnixMs"/>.</summary>
    long WallUnixMs() => _simulationClock.WallUnixMs();

    /// <summary>The wall sample of the current step for calendar rules; outside a step the wall clock.</summary>
    DateTimeOffset WallNow() => DateTimeOffset.FromUnixTimeMilliseconds(WallUnixMs());

    /// <summary>
    /// One fixed step on demand for a host that drives the world itself (tests and admin diagnostics): the loop
    /// step, then the durable economy commit of what it dirtied. Commands answer after that commit, so a host that
    /// steps by hand has to finish the commit before it awaits a reply; only the live loop leaves the batch on the
    /// worker queue and drains it at the next step boundary.
    /// </summary>
    internal void StepSimulation()
    {
        StepSimulationRaw();

        // A hand-stepped host has to see its economy commit before it awaits a command reply. The live loop keeps the
        // batch on the worker queue and drains it at the next step boundary instead (see SimulationLoopAsync).
        if (_economyPersist != null)
        {
            using (_affinity.Step())
                _economyPersist.WaitForAllBatches(TimeSpan.FromSeconds(30), this);
        }
    }

    /// <summary>Test hook: one live-loop step, leaving the durable economy on the worker queue.</summary>
    internal void StepSimulationWithoutEconomyWait() => StepSimulationRaw();

    /// <summary>The step alone: what the live loop runs, leaving the durable economy on the worker queue.</summary>
    void StepSimulationRaw() => RunStep(wall =>
    {
        _simulationTicks.Step(wall);
        _commandLog?.AppendStep(_simulationTicks.Tick, wall);
    });

    /// <summary>Test/diagnostics: wait until every sealed fan-out batch has been delivered.</summary>
    internal void WaitForFanoutIdle() => _fanoutDispatcher.WaitUntilIdle();

    /// <summary>Test hook: one full scheduler step, then waits for async fan-out to finish.</summary>
    internal void RunSimulationStep()
    {
        StepSimulation();
        _fanoutDispatcher.WaitUntilIdle();
        if (_economyPersist != null && !_affinity.OnStep)
        {
            _economyPersist.WaitForAllBatches(TimeSpan.FromSeconds(30), this);
            using (_affinity.Step())
                _economyPersist.DrainCompletions(this);
        }
    }

    /// <summary>
    /// Test hook: runs <paramref name="body"/> with world ownership, without advancing the scheduler. It is a step
    /// body, so it never waits on a durable economy commit; it drains completions when it returns.
    /// </summary>
    internal void RunOnWorldThread(Action body)
    {
        using (_affinity.Step())
        {
            SimulationThreadMarker.Enter();
            try
            {
                body();
            }
            finally
            {
                SimulationThreadMarker.Exit();
            }

            _economyPersist?.DrainCompletions(this);
        }
    }

    /// <summary>Test hook: runs <paramref name="body"/> with world ownership, without advancing the scheduler.</summary>
    internal T RunOnWorldThread<T>(Func<T> body)
    {
        using (_affinity.Step())
        {
            SimulationThreadMarker.Enter();
            try
            {
                return body();
            }
            finally
            {
                SimulationThreadMarker.Exit();
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="body"/> as a step with one wall sample, on the calling thread, which owns the world until
    /// the step is over (<see cref="WorldAffinity"/>). Its fan-out is recorded into one batch, sealed when the body
    /// returns and then sent; inventory/warehouse Postgres writes the stages dirtied are flushed before the send.
    /// Commands it applied are answered last.
    /// </summary>
    void RunStep(Action<long> body)
    {
        NotePhase("acquiring-turn");
        using var turn = _affinity.Step();
        SimulationThreadMarker.Enter();
        NotePhase("step-body");
        bool outermost = _fanout.Recording == null;
        try
        {
            WithDeferredInventoryPersist(() =>
            {
                _economyPersist?.DrainCompletions(this);
                _fanout.ConfigureSequence(_simulationTicks.Tick, 0);
                _fanout.Begin();
                try
                {
                    body(_simulationClock.WallUnixMs());
                }
                finally
                {
                    NotePhase("fanout-seal");
                    _fanout.Seal();
                }

                return 0;
            });

            AwaitTestFanoutDelivery();
        }
        finally
        {
            SimulationThreadMarker.Exit();
            if (outermost)
            {
                AwaitTestFanoutDelivery();
                var stranded = _ingress.TakeApplied();
                if (stranded.Count > 0)
                    ZoneCommandIngress.Complete(stranded);
            }
        }
    }

    /// <summary>
    /// After the <c>commands</c> stage: commit the economy those commands dirtied, seal and send their fan-out, then
    /// complete replies. A failed ledger commit does not tell those characters success. Returns
    /// (flush, fanout seal+drain, reply completion) milliseconds. Must run only inside a <see cref="RunStep"/> body
    /// while a fan-out batch is recording.
    /// </summary>
    (double FlushMs, double SealMs, double ReplyMs) ReleaseAppliedCommandReplies(List<CommandSubmitMark>? submits = null)
    {
        _economyPersist?.DrainCompletions(this);

        long flushStart = Stopwatch.GetTimestamp();
        _appliedCommandReleaseObserver?.BeforeEconomyCommitAndReplies(this);
        var taken = TakeAppliedWithCarried();
        bool committed = TryCommitDirtyEconomy(
            discardWithoutPublish: null, heldReplies: taken, out bool repliesHeld, out var own, out var onOtherCommit);
        var applied = own ?? taken;
        HashSet<int>? uncommitted = committed ? null : UncommittedEconomicCharacters();

        double flushMs = RecordCommandPhase(PhaseFlush, flushStart);

        long sealStart = Stopwatch.GetTimestamp();
        double enqueueMs = _fanout.Seal(sealStart, submits?.ToArray());
        double sealMs = RecordCommandPhase(PhaseSeal, sealStart);
        double prepMs = Math.Max(0, sealMs - enqueueMs);
        FineageTelemetry.CommandTimelineMilliseconds.Record(flushMs + prepMs,
            new KeyValuePair<string, object?>("phase", "apply_to_seal"));
        FineageTelemetry.CommandTimelineMilliseconds.Record(enqueueMs,
            new KeyValuePair<string, object?>("phase", "seal_to_fanout_enqueue"));

        AwaitTestFanoutDelivery();

        long replyStart = Stopwatch.GetTimestamp();
        // A batch still on the worker queue answers through its own completion, so this step leaves those replies
        // alone; everything else answers here, including a commit that failed. The test is whether *these* replies
        // rode on a queued batch: "any batch pending" stranded a step's replies forever whenever it had no economy to
        // commit while someone else's logout batch was in flight (#990 reconnect storm: enters that never answered).
        // Inside a step a batch that was not queued (a reservation held by another commit, a full worker queue) is
        // restored dirty and rides the next step's commit, so its replies wait for that commit instead of hearing a
        // failure for a change that is about to land (#1112).
        // A change another commit already took (a logout steals every dirty bag) is not durable until that commit
        // finishes: those replies wait for it across steps instead of hearing success now (#1114).
        if (onOtherCommit != null)
            AnswerOrCarryUncommitted(onOtherCommit, OnOtherCommit(onOtherCommit));
        if (repliesHeld)
            ForgetCarriedSince(applied);
        else if (applied.Count > 0)
        {
            if (committed)
            {
                ForgetCarriedSince(applied);
                ZoneCommandIngress.AnswerAfterFlush(applied, committed, uncommitted, EconomyCommitFailed);
            }
            else
                AnswerOrCarryUncommitted(applied, uncommitted!);
        }
        _fanout.Begin();
        double replyMs = RecordCommandPhase(PhaseReply, replyStart);
        return (flushMs, sealMs, replyMs);
    }

    HashSet<int> UncommittedEconomicCharacters()
    {
        using (_economyLock.Enter())
        {
            var ids = new HashSet<int>(
                _dirtyInventories.Count + _dirtyWarehouses.Count + _dirtyFreight.Count + _dirtyOfflineBags.Count);
            foreach (int id in _dirtyInventories.Keys)
                ids.Add(id);
            foreach (int id in _dirtyWarehouses.Keys)
                ids.Add(id);
            foreach (int id in _dirtyFreight.Keys)
                ids.Add(id);
            foreach (var bag in _dirtyOfflineBags)
                ids.Add(bag.CharacterId);
            return ids;
        }
    }

    /// <summary>
    /// Runs <paramref name="body"/> at the tick the wall clock is in, pinned like a step: test and admin hooks that run
    /// one actor outside the loop.
    /// </summary>
    T AtHookTick<T>(Func<TickContext, T> body)
    {
        long wall = _simulationClock.WallUnixMs();
        _simulationTicks.Resume(wall);
        var tick = new TickContext(_simulationTicks.Tick, _simulationClock.TimeOf(_simulationTicks.Tick), wall);
        using (_simulationClock.Pin(tick))
            return body(tick);
    }

    /// <summary>Per-region streams for <paramref name="purpose"/>, or one injected generator for every region.</summary>
    IRegionRandom Streams(Random? injected, RandomPurpose purpose)
    {
        if (injected is null)
            return new SeededRegionRandom(_simulationSeed, purpose);
        _sharedStreams.Add(purpose);
        return new SharedRegionRandom(injected);
    }

    /// <summary>The stream of one global system: the actor's own (bosses, lottery, mammon, olympiad, manor) or fishing's.</summary>
    Random GlobalStream(RandomPurpose purpose) => new SimulationRandom(SimulationRandom.StreamSeed(_simulationSeed, purpose));

    /// <summary>The stream a roll made by <paramref name="actor"/> draws from: the one of the region that owns it.</summary>
    Random Rng(IRegionRandom streams, ZoneEntity actor) => streams.For(_byId.OwnerOf(actor).Region);

    [MemberNotNull(nameof(_simulationClock), nameof(_regions), nameof(_byId), nameof(_simulationObserver),
        nameof(_simulationTicks), nameof(_regenPlayersStage), nameof(_regenNpcsStage), nameof(_abnormalsStage),
        nameof(_aggressionStage), nameof(_randomWalkStage), nameof(_playerMovementStage), nameof(_npcMovementStage),
        nameof(_borders), nameof(_pendingHitStage), nameof(_autoAttackStage), nameof(_mobAttackStage))]
    void InitSimulation(IRegionPartition partition, ISimulationObserver observer, IRegionExecutor executor)
    {
        _simulationClock = new SimulationClock(ZoneSimulationSettings.StepMilliseconds, _clock);
        _regions = partition;
        _byId = new RegionDirectory<ZoneEntity>(partition, requireOwner: _affinity.Require);
        _simulationObserver = observer;
        if (observer is ZoneSimulationObserver production)
            production.BindNpcDiagnostics(TickNpcDiagnostics);
        _borders = new BorderSnapshots<ZonePresence>(partition, BorderReach);
        _regenPlayersStage = new RegionStage("regen.players", CollectRegenPlayers, (_, id) => RegenPlayer(id), parallel: true);
        _regenNpcsStage = new RegionStage("regen.npcs", CollectRegenNpcs, (_, id) => RegenNpc(id), parallel: true);
        _abnormalsStage = new RegionStage("abnormals", CollectAbnormals, (tick, id) => TickEntityAbnormals(id, tick.NowUnixMs),
            parallel: true);
        _aggressionStage = new AggressionStage(this);
        _randomWalkStage = new RandomWalkStage(this);
        _playerMovementStage = new PlayerMovementStage(this);
        _npcMovementStage = new NpcMovementStage(this);
        _pendingHitStage = new RegionStage("pending-hits", CollectPendingHits, (tick, id) => PendingHitEntity(id, tick.NowUnixMs),
            parallel: true);
        _autoAttackStage = new RegionStage("auto-attacks", CollectAutoAttackers, (tick, id) => AutoAttackEntity(id, tick.NowUnixMs),
            parallel: true);
        _mobAttackStage = new RegionStage("mob-attacks", CollectAiBusy, (tick, id) => MobAttackEntity(id, tick.NowUnixMs),
            parallel: true);

        int slow = ZoneSimulationSettings.SlowPeriodTicks;
        // Every region body runs in a RegionBodyScope, so the executor cannot change the outcome; it only decides
        // whether the stages that allow it spread their regions over worker threads.
        var ticks = new RegionTickScheduler(_simulationClock, executor, observer, new RegionScopes(this));

        // Phase 0: player commands submitted since the last step.
        ticks.AddWorldStage(CommandsStage, ApplyCommands);
        ticks.AddWorldStage("game-time", tick => TickClientGameTime(tick.WallUnixMs));
        ticks.AddWorldStage("client-teleport-pending", tick => TickClientTeleportPending(tick.NowUnixMs));

        // Every step: the former 200 ms combat loop, in its original order.
        ticks.AddRegionStage(_playerMovementStage);
        // Mobius SitDownTask / StandUpTask: ends the 2500 ms sit/stand lock. Without this stage a stand never clears
        // logical sitting (no move, no social, no re-sit) — the legacy RunCombatTickAsync aggregate is test-only.
        ticks.AddWorldStage(SitTransitionsStage, tick => TickSitTransitions(tick.NowUnixMs));
        ticks.AddWorldStage("arena", _ => TickArenaZones());
        ticks.AddWorldStage("npc.paths", TickNpcPathfindStage);
        ticks.AddWorldStage("npc.random-animation", tick => TickNpcRandomAnimations(tick.NowUnixMs));
        ticks.AddRegionStage(_npcMovementStage);
        ticks.AddWorldStage(MovementSettledStage, RecordMovementSettled);
        ticks.AddRegionStage(_randomWalkStage);
        ticks.AddRegionStage(_pendingHitStage);
        ticks.AddWorldStage(CombatTimersStage, DrainCombatTimers);
        ticks.AddWorldStage("pvp-flags", tick => TickPvpFlags(tick.NowUnixMs));
        ticks.AddRegionStage(_autoAttackStage);
        ticks.AddWorldStage("pending-casts", tick => TickPendingCasts(tick.NowUnixMs));
        ticks.AddWorldStage("queued-moves", tick => TickQueuedMoves(tick.NowUnixMs));
        ticks.AddWorldStage("trade-range", _ => TickTradeRange());
        ticks.AddWorldStage("request-expiry", tick => TickPendingRequestExpiry(tick.NowUnixMs));
        ticks.AddWorldStage(PartyActor.StageName, TickParty);
        ticks.AddWorldStage("pending-pickups", tick => TickPendingPickups(tick.NowUnixMs));
        ticks.AddWorldStage("pending-talks", tick => TickPendingTalks(tick.NowUnixMs));
        ticks.AddWorldStage("quest-timers", tick => TickQuestTimers(tick.NowUnixMs));
        ticks.AddWorldStage("feedable-mad-cow", tick => TickFeedableMadCowTimers(tick.NowUnixMs));
        // HP writes made off the simulation thread (handler and flush threads) defer their CE45 test to here.
        ticks.AddWorldStage("quest-low-hp", _ => TickDeferredLowHpChecks());
        ticks.AddWorldStage("wedding-teleport", tick => TickPendingWeddingTeleports(tick.NowUnixMs));
        ticks.AddWorldStage("fear", tick => TickFear(tick.NowUnixMs));
        ticks.AddRegionStage(_aggressionStage);
        ticks.AddWorldStage("leash", tick => TickLeash(tick.NowUnixMs));
        ticks.AddRegionStage(_mobAttackStage);
        ticks.AddWorldStage("summons", tick => TickSummons(tick.NowUnixMs));
        ticks.AddWorldStage("cubics", tick => TickCubics(tick.NowUnixMs));
        ticks.AddWorldStage("duels", tick => TickDuels(tick.NowUnixMs));
        ticks.AddWorldStage("corpse-decay", tick => TickCorpseDecay(tick.NowUnixMs));
        // Same order as the legacy RunCombatTickAsync aggregate: these three only ever ran from it (tests), never live.
        ticks.AddWorldStage("quest-spawns", tick => TickQuestSpawns(tick.NowUnixMs));
        ticks.AddWorldStage("signets", tick => TickSignets(tick.NowUnixMs));
        ticks.AddWorldStage("skill-channels", tick => TickSkillChannels(tick.NowUnixMs));
        ticks.AddWorldStage("attack-stance", tick => TickAttackStance(tick.NowUnixMs));
        ticks.AddWorldStage("force-charge-decay", tick => TickForceChargeDecay(tick.NowUnixMs));
        ticks.AddWorldStage("ground-expiry", tick => TickGroundExpiry(tick.NowUnixMs));
        ticks.AddWorldStage("environment.zones", tick => TickEnvironmentZones(tick.NowUnixMs));
        ticks.AddWorldStage(PunishmentActor.StageName, tick => TickPunishments(tick.NowUnixMs));
        ticks.AddWorldStage("door-auto-close", tick => TickDoorAutoClose(tick.WallUnixMs));
        ticks.AddWorldStage("cursed-weapons", tick => TickCursedWeapons(tick.NowUnixMs));
        ticks.AddWorldStage("sailren-nest", tick => TickSailrenEncounter(tick.NowUnixMs));
        ticks.AddWorldStage("four-sepulchers", tick => TickFourSepulchers(tick.WallUnixMs));

        // Every slow period: the former 3 s loop, in its original order. Calendar schedules (clan deadlines, auctions,
        // sieges, manor, lottery, mammon) take the step's wall sample; the rest follows simulation time.
        ticks.AddRegionStage(_regenPlayersStage, slow);
        ticks.AddRegionStage(_regenNpcsStage, slow);
        // Deletes queue their owner in the same transaction; the zone closes those containers here instead of scanning
        // every owner each tick. Simulation time, not the wall: the interval belongs to the stage that drains it.
        ticks.AddWorldStage("ledger-delete-outbox", tick => TickDrainCharacterDeletedOutbox(tick.NowUnixMs), slow);
        ticks.AddWorldStage("spawns", _ =>
        {
            TickDayNightSpawns();
            TickSpawns();
        }, slow);
        ticks.AddRegionStage(_abnormalsStage, slow);
        // #1230: stat-change broadcast flush on the world tick (100 ms coalescing window, no watcher threads).
        ticks.AddWorldStage("stat-broadcast", _ => FlushStatBroadcasts(), slow);
        ticks.AddWorldStage("bot-suspicion-pulse", tick => PulseAntiBotSessions(tick.NowUnixMs), slow);
        ticks.AddWorldStage(BossActor.StageName, tick => SpawnBosses(_bosses.Step(tick)), slow);
        ticks.AddWorldStage(DimensionalRiftActor.StageName, TickDimensionalRift, slow);
        ticks.AddWorldStage(ClanActor.StageName, tick => DissolveClans(tick, _clan.Step(tick)), slow);
        ticks.AddWorldStage(HallAuctionActor.StageName, TickHallAuctions, slow);
        ticks.AddWorldStage(HallFunctionActor.StageName, tick =>
        {
            TickHallDecoEnter();
            TickHallFunctions(tick);
        }, slow);
        ticks.AddWorldStage(SiegeActor.StageName, TickSieges, slow);
        ticks.AddWorldStage(ChSiegeActor.StageName, TickChSieges, slow);
        ticks.AddWorldStage(ManorActor.StageName, tick => ApplyManorModes(_manor.Step(tick)), slow);
        ticks.AddWorldStage("fishing", tick => TickFishing(tick.NowUnixMs), slow);
        ticks.AddWorldStage(LotteryActor.StageName, tick => AnnounceLottery(_lottery.Step(tick)), slow);
        ticks.AddWorldStage(FishingChampionshipActor.StageName, tick => _fishingChampionship.Step(tick), slow);
        ticks.AddWorldStage(MonsterRaceActor.StageName, tick => AnnounceMonsterRace(_monsterRace.Step(tick)), slow);
        ticks.AddWorldStage(SevenSignsActor.StageName, tick => ApplySevenSignsPeriods(_sevenSigns.Step(tick)), slow);
        ticks.AddWorldStage(SevenSignsFestivalActor.StageName, TickSevenSignsFestival, slow);
        ticks.AddWorldStage(MammonActor.StageName, tick => PlaceMammons(_mammon.Step(tick)), slow);
        ticks.AddWorldStage(OlympiadActor.StageName, tick => ApplyOlympiad(_olympiad.Step(tick)), slow);

        // End-of-tick barrier: owners change only here, after every stage of the step has run.
        ticks.AddWorldStage(HandoffStage, HandOff);
        _simulationTicks = ticks;
    }
}
