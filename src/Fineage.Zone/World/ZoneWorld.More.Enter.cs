using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Security.Behavior;
using Fineage.Zone.Geo;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.Drops;
using Fineage.Zone.Bosses;
using Fineage.Game.Shops;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Shops;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.Dungeons;
using Fineage.Zone.Siege;
using Fineage.Zone.Olympiad;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Zone.Net;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly ConcurrentDictionary<int, SemaphoreSlim> _enterChainLocks = new();

    readonly SemaphoreSlim _enterLoads = new(
        ZoneSimulationSettings.EnterLoadConcurrency,
        ZoneSimulationSettings.EnterLoadConcurrency);

    static readonly TimeSpan EnterFenceRollbackTimeout = TimeSpan.FromSeconds(5);

    public async Task<bool> TryEnterAsync(ZoneSession session, CancellationToken ct) =>
        await EnterWithSnapshotAsync(session, static _ => Fineage.Zone.Net.EnterSnapshot.MinimalEnterSnapshot(), ct).ConfigureAwait(false) != null;

    sealed record EnterOutcome<T>(T Projection, int Known, int X, int Y, int Z);

    /// <summary>A character loaded off the simulation thread, not yet in the world.</summary>
    internal sealed class EnteringPlayer
    {
        public ZoneEntity? Entity { get; init; }
        public CharacterRecord? Stored { get; init; }
        public long CharacterEpoch { get; init; }
        public long PetEpoch { get; init; }
        public string? Failure { get; init; }
    }

    /// <summary>
    /// Load the character off the simulation thread, let <paramref name="projectOffTick"/> build the self frames
    /// from that body, then insert it through the command scheduler. The insert is the same
    /// <c>request:enter</c> admission as every other command.
    /// </summary>
    internal async Task<Fineage.Zone.Net.EnterSnapshot?> EnterWithSnapshotAsync(
        ZoneSession session,
        Func<ZoneEntity, Fineage.Zone.Net.EnterSnapshot> commit,
        CancellationToken ct,
        Action<ZoneEntity>? projectOffTick = null)
    {
        ZoneEnterFailure.Clear(session);
        EnterOutcome<Fineage.Zone.Net.EnterSnapshot>? entered = null;
        long deadline = Stopwatch.GetTimestamp() + (long)(EnterChainBudget.TotalSeconds * Stopwatch.Frequency);
        SemaphoreSlim? enterGate = session.ObjectId > 0
            ? _enterChainLocks.GetOrAdd(session.ObjectId, static _ => new SemaphoreSlim(1, 1))
            : null;
        if (enterGate != null)
            await enterGate.WaitAsync(ct).ConfigureAwait(false);
        int reenterPetControl = 0;
        try
        {
            while (true)
            {
                bool resumeDeferredReenter = !session.InWorld && HasDeferredInventory(session.ObjectId);
                // #1116: chain after this character's previous logout save, and read the store only once it is durable.
                string? waitRefusal = await AwaitPreviousSaveAsync(
                    session.ObjectId,
                    session.InWorld || resumeDeferredReenter,
                    deadline,
                    ct).ConfigureAwait(false);
                if (waitRefusal != null)
                {
                    ZoneEnterFailure.SetRetryable(session, waitRefusal);
                    ZoneLog.Warn(waitRefusal);
                    return null;
                }

                Task<bool>? reenterEconomy = null;
                if (session.InWorld || resumeDeferredReenter)
                {
                    bool barrierTracked = false;
                    try
                    {
                        if (session.InWorld)
                        {
                            bool detached = await OnSimulationAsync(session, "reenter-prepare", () =>
                            {
                                using var enterScope = _syncIo.EnterScope();
                                return TryPrepareSameSessionReenterDetach(session, out reenterPetControl);
                            }, ct).ConfigureAwait(false);
                            if (!detached)
                                return null;
                        }

                        barrierTracked = IsSameSessionReenterBarrierPending(session.ObjectId)
                            || resumeDeferredReenter;
                        if (resumeDeferredReenter && !IsSameSessionReenterBarrierPending(session.ObjectId))
                            _sameSessionReenterBarrier[session.ObjectId] = 0;

                        if (!TryEnqueueReenterEconomyBarrier(session.ObjectId, deadline, ct, out reenterEconomy))
                        {
                            session.EnterRefusal = $"enter refused: character {session.ObjectId} economy commit failed";
                            ZoneEnterFailure.SetRetryable(session, session.EnterRefusal);
                            ZoneLog.Warn(session.EnterRefusal);
                            return null;
                        }

                        string? barrierRefusal = await AwaitSameSessionReenterBarrierOffStepAsync(
                            session.ObjectId,
                            reenterEconomy,
                            reenterPetControl,
                            deadline,
                            ct).ConfigureAwait(false);
                        barrierTracked = false;
                        if (barrierRefusal != null)
                        {
                            ZoneEnterFailure.SetRetryable(session, barrierRefusal);
                            ZoneLog.Warn(barrierRefusal);
                            return null;
                        }
                    }
                    finally
                    {
                        if (barrierTracked && IsSameSessionReenterBarrierPending(session.ObjectId))
                            ClearSameSessionReenterBarrier(session.ObjectId);
                    }
                }

                EnteringPlayer loaded = await LoadEnteringPlayerAsync(session, ct).ConfigureAwait(false);
                if (loaded.Failure != null || loaded.Entity == null)
                {
                    string reason = loaded.Failure ?? $"enter refused: character {session.ObjectId} load produced no player";
                    ZoneEnterFailure.SetRetryable(session, reason);
                    ZoneLog.Warn(reason);
                    return null;
                }

                AccountSessionLeaseEnterResult enterLease = await _sessionLeases
                    .ConfirmEnterAsync(session, ct)
                    .ConfigureAwait(false);
                if (enterLease.Status != AccountSessionLeaseEnterStatus.Confirmed)
                {
                    string reason = enterLease.Status switch
                    {
                        AccountSessionLeaseEnterStatus.MirrorRefused => "session fence rejected in mirror at enter",
                        AccountSessionLeaseEnterStatus.DatabaseRefused => "session fence rejected in database at enter",
                        _ => "session fence rejected at enter",
                    };
                    ZoneEnterFailure.SetOwnershipLost(session, reason);
                    ZoneLog.Warn($"{reason} character={session.ObjectId} account={session.Account}");
                    return null;
                }

                session.PendingEnterSelfPrepare = Fineage.Zone.Net.EnterSelfPrepare.FromStored(loaded.Stored, _game.Items, _itemIds);
                try
                {
                    projectOffTick?.Invoke(loaded.Entity);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    session.PendingEnterSelfPrepare = null;
                    session.PendingEnterProjection = null;
                    string frame = ex.StackTrace?.Split('\n', 2)[0].Trim() ?? "";
                    string reason = $"enter refused: character {session.ObjectId} self projection failed: {ex.GetType().Name}: {ex.Message}"
                        + (frame.Length == 0 ? "" : $" ({frame})");
                    ZoneEnterFailure.SetRetryable(session, reason);
                    ZoneLog.Warn(reason);
                    return null;
                }
                bool stale = false;
                List<(UnlinkPersistSnapshot Snapshot, LogoutSave Save)>? evictedForReload = null;
                try
                {
                    using var enterScope = _syncIo.EnterScope();
                    entered = await OnSimulationAsync(session, "enter", () =>
                    {
                        if (!TryInsertEnteringPlayer(session, loaded, out int known, out int x, out int y, out int z, out evictedForReload, out stale))
                            return null;
                        CountOnlinePlayers();
                        if (!TryGetLivePlayer(session, out var player))
                            throw new InvalidOperationException($"object {session.ObjectId} entered without a live player");
                        return new EnterOutcome<Fineage.Zone.Net.EnterSnapshot>(commit(player), known, x, y, z);
                    }, ct).ConfigureAwait(false);
                }
                finally
                {
                    session.PendingEnterSelfPrepare = null;
                    session.PendingEnterProjection = null;
                    string? syncIo = _syncIo.ConsumeSummary();
                    if (syncIo != null)
                        ZoneLog.Warn($"enter object={session.ObjectId} sync-io on simulation thread: {syncIo}");
                }

                // Another session still held this character: it was evicted now, so this load predates its last state.
                // Its save runs before the next load (AwaitPreviousSaveAsync waits for the save registered at the evict).
                if (evictedForReload != null)
                    await PersistEvictedAsync(evictedForReload).ConfigureAwait(false);
                if (!stale)
                    break;
                if (Stopwatch.GetTimestamp() < deadline)
                    continue;
                string changed = $"enter refused: character {session.ObjectId} changed while loading for {EnterChainBudget.TotalSeconds:0.#}s";
                ZoneEnterFailure.SetRetryable(session, changed);
                ZoneLog.Warn(changed);
                return null;
            }
        }
        finally
        {
            if (session.ObjectId > 0)
                ClearSameSessionReenterBarrier(session.ObjectId);
            enterGate?.Release();
        }

        if (entered == null)
        {
            if (session.EnterFailureKind == EnterFailureKind.None)
            {
                ZoneEnterFailure.SetOwnershipLost(
                    session,
                    $"enter refused: character {session.ObjectId} insert returned no outcome");
            }

            return null;
        }

        try
        {
            RequireValidSessionLease(session);
            SavePresence(session, entered.X, entered.Y, entered.Z, touchAccess: true);
            _sessionLeases.TrackOnline(session);
        }
        catch (Exception ex)
        {
            string log = ex is OperationCanceledException
                ? $"enter fence/presence cancelled character={session.ObjectId} account={session.Account}"
                : $"enter fence/presence failed character={session.ObjectId} account={session.Account}: {ex.GetType().Name}: {ex.Message}";
            ZoneEnterFailure.SetOwnershipLost(session, log);
            ZoneLog.Warn(log);
            if (!await RollbackEnterAfterFenceFailureAsync(session).ConfigureAwait(false))
                ZoneLog.Error(
                    $"enter fence rollback failed character={session.ObjectId} account={session.Account} inWorld={session.InWorld}");
            return null;
        }
        ZoneLog.EnterWorld(session, entered.Known);
        SendPcCafeOnEnter(session);
        return entered.Projection;
    }

    /// <summary>
    /// Detach a player inserted before a post-insert session-fence failure. Uses a bounded rollback token that is
    /// not linked to the client request (#1422).
    /// </summary>
    internal async Task<bool> RollbackEnterAfterFenceFailureAsync(ZoneSession session)
    {
        using var rollbackCts = new CancellationTokenSource(EnterFenceRollbackTimeout);
        try
        {
            int result = await OnSimulationAsync(session, "enter-fence-rollback", () =>
            {
                if (!session.InWorld)
                    return 1;

                var watchers = SnapshotKnownPlayers(session).ConvertAll(peer => peer.ObjectId);
                uint despawnGeneration = 0;
                if (_byId.TryGetValue(session.ObjectId, out var rollbackEntity))
                    despawnGeneration = RequireWireGeneration(rollbackEntity);
                else if (!TryGetEntityWireGeneration(session.ObjectId, out despawnGeneration))
                    ZoneLog.Error($"enter fence rollback despawn missing wire generation objectId={session.ObjectId}");
                if (!TryDetachPlayer(session, capturePersist: false, out _, out _))
                {
                    ZoneLog.Error(
                        $"enter fence rollback detach refused character={session.ObjectId} account={session.Account}");
                    return -1;
                }

                CountOnlinePlayers();
                if (watchers.Count > 0 && session.ObjectId != 0 && despawnGeneration != 0)
                    NetBridge?.FanoutEntityDespawn(watchers, session.ObjectId, despawnGeneration);
                return 1;
            }, rollbackCts.Token).ConfigureAwait(false);
            return result > 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ZoneLog.Error(
                $"enter fence rollback threw character={session.ObjectId} account={session.Account}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        catch (OperationCanceledException) when (rollbackCts.IsCancellationRequested)
        {
            ZoneLog.Error(
                $"enter fence rollback timed out after {EnterFenceRollbackTimeout.TotalSeconds:0.#}s character={session.ObjectId} account={session.Account}");
            return false;
        }
    }

    async Task<EnteringPlayer> LoadEnteringPlayerAsync(ZoneSession session, CancellationToken ct)
    {
        await _enterLoads.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => LoadEnteringPlayer(session), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The first frame is often inside the BCL (Dictionary.TryInsert); name the first Fineage frame too and
            // keep the whole trace in the log so a load-path race can be found from one run.
            string frame = ex.StackTrace?.Split('\n', 2)[0].Trim() ?? "";
            string? ours = ex.StackTrace?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains(" Fineage.", StringComparison.Ordinal));
            if (ours != null && ours != frame)
                frame = $"{frame} <- {ours}";
            ZoneLog.Error($"enter load failed character={session.ObjectId}: {ex}");
            return new EnteringPlayer
            {
                Failure = $"enter refused: character {session.ObjectId} load failed: {ex.GetType().Name}: {ex.Message}"
                    + (frame.Length == 0 ? "" : $" ({frame})")
            };
        }
        finally
        {
            _enterLoads.Release();
        }
    }

    EnteringPlayer LoadEnteringPlayer(ZoneSession session)
    {
        if (session.ObjectId <= 0)
            return new EnteringPlayer { Failure = $"enter refused: character id {session.ObjectId} is not bound" };

        if (_accounts != null)
        {
            var characterFlush =
                _snapshots.RequestFlush(CharacterPersistWorker.CharacterDomain, session.ObjectId);
            var petFlush = _snapshots.RequestFlush(CharacterPersistWorker.PetDomain, ownerId: null);
            TimeSpan drainBudget = TimeSpan.FromSeconds(2);
            if (!_snapshots.WaitFlush(characterFlush, drainBudget)
                || !_snapshots.WaitFlush(petFlush, drainBudget))
            {
                return new EnteringPlayer
                {
                    Failure = $"enter refused: character {session.ObjectId} snapshots did not drain within 2s"
                };
            }
        }

        long characterEpoch = _snapshots.OwnerEpoch(CharacterPersistWorker.CharacterDomain, session.ObjectId);
        long petEpoch = _snapshots.DomainEpoch(CharacterPersistWorker.PetDomain);
        CharacterRecord? stored = _accounts?.FindById(session.Account, session.ObjectId);
        // #984: a saved row naming an id the data no longer has refuses the enter with every name, before anything is
        // built. Loading without it would drop the row from the live state and the next save would delete it.
        Fineage.Zone.Persistence.StoredStateAudit.RequireLoadable(stored, _game, _henna);
        var entity = BuildEnteringPlayer(session, stored);
        return new EnteringPlayer
        {
            Entity = entity,
            Stored = stored,
            CharacterEpoch = characterEpoch,
            PetEpoch = petEpoch
        };
    }

    ZoneEntity BuildEnteringPlayer(ZoneSession session, CharacterRecord? stored)
    {
        var spawn = SpawnFor(session, stored);
        var inventory = LoadInventory(session, stored);
        var vitals = LoadVitals(session, stored);
        var warehouse = new PrivateWarehouse(_game.Items, _itemIds);
        if (stored?.Warehouse != null)
            warehouse.Restore(stored.Warehouse.Select(item => new WarehouseRow(item.ItemId, item.Count, item.EnchantLevel, item.ObjectId)));
        LogWarehouseLoad("warehouse", session.ObjectId, warehouse);
        var entity = new ZoneEntity
        {
            ObjectId = session.ObjectId,
            Kind = ZoneEntityKind.Player,
            Name = session.Name,
            Title = stored?.Title ?? "",
            X = spawn.X,
            Y = spawn.Y,
            Z = spawn.Z,
            ClassId = session.ClassId,
            RunSpeed = MoveSpeed(session.ClassId).run,
            WalkSpeed = MoveSpeed(session.ClassId).walk,
            Dex = DexOf(session.ClassId),
            BaseSwimRunSpeed = ZoneCombat.DefaultSwimSpeed,
            BaseSwimWalkSpeed = ZoneCombat.DefaultSwimSpeed,
            Running = true,
            Session = session,
            Inventory = inventory,
            MaxHp = vitals.maxHp,
            CurHp = vitals.hp,
            MaxMp = vitals.maxMp,
            CurMp = vitals.mp,
            MaxCp = vitals.maxCp,
            CurCp = vitals.cp,
            Level = vitals.level,
            Race = vitals.race,
            Sex = vitals.sex,
            ClanId = ClanIdFor(session.ObjectId),
            Warehouse = warehouse,
            Newbie = stored?.Newbie ?? true,
            DeathPenaltyLevel = Math.Clamp(stored?.DeathPenaltyLevel ?? 0, 0, DeathPenalty.MaxLevel),
            Karma = Math.Max(0, stored?.Karma ?? 0),
            PkKills = Math.Max(0, stored?.PkKills ?? 0),
            PvpKills = Math.Max(0, stored?.PvpKills ?? 0)
        };
        // Mobius Player.load sets the stored Cp/HP/MP before EnterWorld builds UserInfo (Player.java:6673-6682, then
        // EnterWorld.java:153), and EnterWorld.java:233-236 turns a sub-0.5 bar into a dead body. Both run here, on the
        // loaded body: every enter reader — the off-tick UserInfo/PlayerStats/EntitySpawn projection, the knownlist, the
        // spawn the peers get — then sees the real bar by construction, exactly as Mobius' live-player burst does.
        //
        // Deliberately no CE45 here. Mobius loads quest states in Quest.playerEnter (EnterWorld.java:350), after
        // UserInfo (:153), so the getQuestState("Q00255_Tutorial") guard inside setCurrentHp (PlayerStatus.java:320)
        // is null at Player.java:6674 and CE45 never fires on login. The login tutorial event is UC
        // (EnterWorld.java:725-732), which the burst already carries. A second CE45 path on enter would be a
        // divergence, not a parity fix.
        EnsureLoadedBodyState(entity);
        LoadHenna(entity, stored);
        LoadClassState(entity, stored);
        SyncOlympiadNoblesse(entity);
        LoadQuestProgress(session, entity, stored);
        LoadLearnedSkills(entity, stored);
        LoadKnownRecipes(entity, stored);
        RefreshKnownSkills(entity);
        if (NeedsStarterInventory(stored))
            GrantStarterKitBody(entity);
        RefreshGearSkills(entity);
        RefreshPlayerMaxima(entity, fanout: false);
        RestoreStoredEffects(entity, stored);
        int penalty = WeightPenaltyLevelOf(entity);
        if (penalty != entity.WeightPenaltyLevel)
        {
            entity.WeightPenaltyLevel = penalty;
            RefreshRunSpeed(entity);
        }

        LoadShortcuts(entity, stored);
        LoadMacros(entity, stored);
        RefreshGradePenalty(entity);
        EnsureFreightLoaded(entity, stored);
        // The load-test combat profile is NOT applied here: this body is built off the simulation thread, and the
        // profile's inventory writes funnel through SaveInventory, whose weight refresh reads the live directory —
        // only the step may. It runs at the insert (TryInsertEnteringPlayer), and CommitEnter rebuilds the self
        // frames whenever admission changed the body they were projected from.
        return entity;
    }

    /// <summary>
    /// Mobius <c>Player.load</c> restores Cp/HP/MP from the row (<c>Player.java:6673-6675</c>) and <c>EnterWorld</c>
    /// marks a sub-0.5 bar dead (<c>EnterWorld.java:233-236</c>; <c>Player.java:6678-6682</c> does it once more and
    /// also stops regen). The HP is written through <see cref="ZoneEntity.CurHp"/> on the loaded body, which is the
    /// same write path Mobius takes: <c>setCurrentHp</c> clamps to max (<c>CreatureStatus.java:272-292</c>), so a row
    /// bar above the live maximum comes back at the maximum instead of over it.
    /// <para>
    /// A character that logged out dead comes back as a corpse, not a standing player: the dead flag halts regen
    /// (<c>PlayerStatus.doRegeneration</c> skips it), refuses move/cast/item use, and is what the spawn and
    /// <c>Die</c> frames carry so the client shows the death screen instead of a living body at full bars.
    /// </para>
    /// </summary>
    static void EnsureLoadedBodyState(ZoneEntity entity)
    {
        if (entity.MaxHp > 0 && entity.CurHp > entity.MaxHp)
            entity.CurHp = entity.MaxHp; // hp-write: Mobius setCurrentHp clamp, not incoming damage
        if (entity.CurHp > 0)
            return;
        entity.Dead = true;
        entity.Running = false;
    }

    public Task LeaveAsync(ZoneSession session, CancellationToken ct) => LeaveAsync<object>(session, null, ct);

    /// <summary>
    /// Takes the session's player out of the world on the simulation thread; <paramref name="projectBefore"/> runs on
    /// the live player first, in the same step (what its peers must be told). Null when it was not in the world.
    /// </summary>
    internal async Task<T?> LeaveAsync<T>(ZoneSession session, Func<ZoneEntity, T>? projectBefore, CancellationToken ct)
        where T : class
    {
        if (session.ObjectId == 0)
            return null;
        var (projection, snapshot, save) = await OnSimulationAsync(session, "leave", () =>
        {
            var before = projectBefore != null && TryGetLivePlayer(session, out var player) ? projectBefore(player) : null;
            TryDetachPlayer(session, capturePersist: true, out _, out var captured);
            CountOnlinePlayers();
            // Registered in the detach step, so an enter of this character inserting from now on sees the save (#1116).
            var registered = captured != null ? BeginLogoutSave(session.ObjectId) : null;
            return (before, captured, registered);
        }, ct).ConfigureAwait(false);
        if (snapshot == null)
            return projection;

        var unlinked = snapshot.Value;
        // The writes are synchronous and wait on Postgres, so they run on the logout lane while this handler awaits;
        // on the thread pool a reconnect storm parked every pool thread here (#1110).
        try
        {
            await _logoutPersist.RunAsync(() =>
            {
                try
                {
                    PersistUnlinkSnapshot(unlinked);
                    // Logout writes the pending snapshots, skipping backoff, so the leave does not return while they
                    // are still only queued. The lease is released only after that flush (SEC-4 fencing).
                    CompleteCharacterLogoutPersist(session.ObjectId, session);
                }
                finally
                {
                    // The character's own writes are done; the world sidecars below do not hold its enter.
                    EndLogoutSave(session.ObjectId, save!);
                }

                _sevenSigns.Engine.Save();
                _bosses.Schedule.Save();
            }).ConfigureAwait(false);
        }
        finally
        {
            EndLogoutSave(session.ObjectId, save!);
        }
        RecordBehavioral(session, BehavioralGameplayEventKind.SessionLeave);
        ClearGameplayMovementSample(session.ObjectId);
        ZoneLog.LeaveWorld(session);
        return projection;
    }

    public Task<string?> TryMoveAsync(ZoneSession session, int destX, int destY, int destZ, CancellationToken ct)
    {
        MoveTryResult result = TryMoveDetailed(session, destX, destY, destZ);
        return Task.FromResult(result.Error);
    }

    /// <summary>Like <see cref="TryMove"/> but also persists presence on success (shared by <see cref="MoveCommand"/>).</summary>
    internal MoveTryResult TryMoveDetailed(ZoneSession session, int destX, int destY, int destZ)
    {
        MoveTryResult result = TryMove(session, destX, destY, destZ);
        if (result.Error == null)
            MaybeSavePresenceOnMove(session);
        return result;
    }

    bool TryInsertEnteringPlayer(
        ZoneSession session,
        EnteringPlayer loaded,
        out int known,
        out int enterX,
        out int enterY,
        out int enterZ,
        out List<(UnlinkPersistSnapshot Snapshot, LogoutSave Save)>? evictedForReload,
        out bool stale)
    {
        using var tryTimer = Fineage.Zone.Net.EnterMetrics.MeasureTryEnter();
        known = 0;
        enterX = enterY = enterZ = 0;
        evictedForReload = null;
        stale = false;
        var entity = loaded.Entity;
        if (entity == null || session.ObjectId <= 0)
            return false;
        if (!TryPrepareSameSessionReenter(session, loaded.CharacterEpoch, loaded.PetEpoch, out stale))
            return false;

        long enterNow = NowUnixMs();
        if (PunishmentBlocksEnter(session, enterNow))
        {
            ZoneEnterFailure.SetRetryable(
                session,
                $"enter refused: object={session.ObjectId} account={session.Account} reason=ban");
            return false;
        }
        if (_byId.TryGetValue(session.ObjectId, out var occupied) && occupied.Kind != ZoneEntityKind.Player)
            return false;

        else if (_byId.TryGetValue(session.ObjectId, out var current) &&
                 current.Session != null &&
                 !ReferenceEquals(current.Session, session))
        {
            FlushLiveEconomyBeforeEvict(current.Session, current);
            if (TryDetachPlayer(current.Session, capturePersist: true, out _, out var evicted))
            {
                // The load ran while that session was live, so it misses whatever that session changed. Evict it,
                // register its save, and load again once the save lands instead of inserting the stale body.
                CountOnlinePlayers();
                evictedForReload = [(evicted!.Value, BeginLogoutSave(session.ObjectId))];
                stale = true;
                return false;
            }
        }

        // A logout save registered after the enter's wait began, or economy not durable yet: the load may be older
        // than the store is about to be. Load again after it lands (#1116). A live holder was evicted just above.
        if (PreviousSaveInFlight(session.ObjectId))
        {
            stale = true;
            return false;
        }

        // On the simulation thread (#1116): the clan actor's penalty maps are plain dictionaries the step owns. Written
        // from the parallel enter loads, a reconnect storm corrupted them and every later enter threw.
        RememberPenalties(session, loaded.Stored);
        // One subscription per live player: the HP setter asks this for every assignment (Mobius setCurrentHp's CE45).
        entity.HpChanged = OnPlayerHpChanged;
        BindPlayerWireGenerationFromRegistry(entity);
        _byId[entity.ObjectId] = entity;
        if (entity.Abnormals.Count > 0)
            _byId.Join(entity, ActiveSets.WithAbnormals);
        // After any previous session for this id has left: leave unloads the lists, and the new player needs its own.
        LoadSocialLists(entity, loaded.Stored);
        // These read the live directory (partner, pledge class). The entity is in it now, and only this thread may read it.
        ApplyWeddingOnEnter(entity);
        SyncClanStanding(entity);
        // No-restart oust and rule-zone membership are world admission. Oust moves the body before AOI enter.
        ApplyNoRestartOnLogin(entity, loaded.Stored?.LastAccess);
        UpdateEffectZoneMembership(entity);
        UpdateRuleZoneState(entity);
        BossZoneOnLoginAfterEnter(entity);
        // Login-created characters already have the kit in the store; this still posts
        // the create grant if the journal has never seen the account.
        ApplyStarterKitLedger(entity);
        // Load-test bots derive their class/level/inventory here, on the simulation thread: the profile's
        // SaveInventory funnel reads the live directory, which only this thread may touch. The off-tick self
        // projection predates it, so CommitEnter's fingerprint misses and the burst is rebuilt from this body.
        if (LoadTestCombatProfileNeeded(entity))
            TryApplyLoadTestCombatProfile(entity);
        // The enter ItemList is version 1. The client treats 0 as "no version" and would not track later updates.
        entity.Inventory?.EstablishCursor();
        _aoi.Enter(entity.ObjectId, entity.X, entity.Y);
        session.InWorld = true;
        RecordBehavioral(session, BehavioralGameplayEventKind.SessionEnter);
        NoteInWorldPlayer(entity);
        _chat.Entered(entity.ObjectId, entity.Name);
        session.X = entity.X;
        session.Y = entity.Y;
        session.Z = entity.Z;
        enterX = entity.X;
        enterY = entity.Y;
        enterZ = entity.Z;

        // The enter sequence itself (UserInfo, ItemList, SkillList, spawns) is Net-only and lives in
        // NetZoneServer.OnEnterAsync; the knownlist is still built here because the sim owns it.
        BindKnownlistOnEnter(entity);

        // Region activation + NPC think scheduling runs on the combat/AI tick (see CollectNpcThink); skipping it here
        // avoids O(active-region NPCs) TrackThink work inside request:enter during bot ramp.

        AnnounceClanEnter(entity);
        FriendPlayerEnteredWorld(entity);
        RiftSanitizeLogin(entity);
        SyncPunishmentsOnEnter(session, entity, enterNow);
        CheckCursedWeaponOnEnter(entity);
        TryProvisionLoadTestEconomyHammer(session, entity);
        known = entity.Knownlist.Count;
        return true;
    }

    void BindKnownlistOnEnter(ZoneEntity entity)
    {
        using var aoiTimer = Fineage.Zone.Net.EnterMetrics.MeasureTryAoiBind();
        bool selfIsGm = entity.Kind == ZoneEntityKind.Player && _admin.IsAdminAccount(entity);
        foreach (int id in _aoi.GetVisible(entity.ObjectId))
        {
            if (!_byId.TryGetValue(id, out var other) || other.InstanceId != entity.InstanceId)
                continue;
            if (other.Kind == ZoneEntityKind.Player && other.Session is not { InWorld: true })
                continue;
            // Same hide rule as CollectVisible / LinkSeen: invisible entities stay off a non-GM knownlist.
            if (other.Invisible && !selfIsGm)
                continue;
            entity.Knownlist.Add(id);
            TrackWatcher(entity.ObjectId, id);
            if (other.Session != null)
            {
                if (!(entity.Invisible && !_admin.IsAdminAccount(other)))
                {
                    other.Knownlist.Add(entity.ObjectId);
                    TrackWatcher(id, entity.ObjectId);
                }
            }
            else
                TrackThink(other);
        }

        // Enter bound the knownlist at this position; later move starts compare their destination cell to this
        // anchor instead of the AOI store so a boundary crossed before the first tick is not skipped.
        StampKnownlistRefreshAnchor(entity);
    }

}
