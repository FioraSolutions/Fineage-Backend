using System.Diagnostics;
using Fineage.Zone;
using Fineage.Zone.Persistence;

namespace Fineage.Zone.World;

/// <summary>P1-10: detach and persist every online player, then refuse further commands.</summary>
public sealed partial class ZoneWorld : IDisposable
{
    /// <summary>
    /// One simulation step that detaches and persists every online player. Safe to call when the loop already saved on
    /// cancel (no-op when nobody is online).
    /// </summary>
    public void ShutdownGracefully()
    {
        ShutdownSaveOnlinePlayers();
        CloseCommandIngress("zone shutdown");
        _fanoutDispatcher.WaitUntilIdle(TimeSpan.FromSeconds(30));
        Dispose();
    }

    /// <summary>
    /// Starts every persist worker the world owns: character snapshots, economy persist and logout persist.
    /// <see cref="StartSimulation"/> calls this before its loop; a host that pumps commands without the loop
    /// (the test stand) calls the same method, so economy batches ride the worker queue and held replies answer
    /// from completions exactly as on the live loop. Each worker's <c>Start</c> is a no-op when already running,
    /// so this is idempotent <see cref="StopPersistWorkers"/>' mirror.
    /// </summary>
    internal void StartPersistWorkers()
    {
        _snapshots.Start();
        _clanWorldPersist.Start();
        _sessionLeases.Start();
        _economyPersist?.Start();
        _logoutPersist.Start();
    }

    /// <summary>
    /// Stops every thread the world owns: the logout, character-snapshot and economy persist workers (each flushes what it
    /// still holds first) and the fan-out dispatcher. The simulation loop does the persist half in its own shutdown and
    /// the dispatcher half is <see cref="ShutdownGracefully"/>; a world that was never run through a loop (a tool, a test
    /// harness, an embedding host) is stopped by its owner through <see cref="Dispose"/>. Every step is idempotent.
    /// </summary>
    internal void StopPersistWorkers()
    {
        _logoutPersist.Stop(TimeSpan.FromSeconds(30));
        _sessionLeases.Stop();
        _snapshots.Stop();
        _clanWorldPersist.Stop();
        _economyPersist?.Stop();
    }

    /// <summary>Owner-driven stop of everything the world started. Does not save players; that is <see cref="ShutdownGracefully"/>.</summary>
    public void Dispose()
    {
        StopPersistWorkers();
        StopBehavioralObservation();
        StopGameplaySecurity();
        _fanoutDispatcher.Dispose();
    }

    /// <summary>Waits for the background simulation loop to finish (including its shutdown save).</summary>
    public Task WaitSimulationAsync() => _simulation ?? Task.CompletedTask;

    internal void ShutdownSaveOnlinePlayers()
    {
        long deadline = Stopwatch.GetTimestamp()
            + (long)(CharacterPersistWorker.ShutdownFlushBudget.TotalSeconds * Stopwatch.Frequency);
        var unsaved = new List<int>();
        RunStep(_ =>
        {
            foreach (var entity in Players().ToList())
            {
                if (entity.Session is not { } session)
                    continue;
                TimeSpan remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
                if (remaining <= TimeSpan.Zero)
                {
                    unsaved.Add(session.ObjectId);
                    continue;
                }

                if (!TryDetachPlayer(session, capturePersist: true, out ZoneEntity? detached, out var snapshot) ||
                    snapshot == null)
                    continue;

                PersistUnlinkSnapshot(snapshot.Value);
                try
                {
                    CompleteCharacterLogoutPersist(session.ObjectId, session, remaining);
                }
                catch (Exception ex)
                {
                    unsaved.Add(session.ObjectId);
                    ZoneLog.Error(
                        $"shutdown save failed character={session.ObjectId} account={session.Account}: {ex}");
                }

                ZoneLog.LeaveWorld(session);
            }

            if (unsaved.Count > 0)
            {
                ZoneLog.Error(
                    $"shutdown save timed out before every character was durable characters=[{string.Join(',', unsaved.Order())}]");
            }

            CountOnlinePlayers();
            // Server-wide sidecars (SevenSigns, boss schedule, …) stay after per-player logout commits so shutdown
            // does not add parallel economy contention on shared state. They are marked dirty here and written in the
            // final quiescence flush after persist workers stop (#1477).
            _stateFlushes.FlushAll();
            if (_clanWorldPersist.IsRunning)
            {
                TimeSpan clanRemaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
                if (clanRemaining > TimeSpan.Zero)
                {
                    var clanFlush = _clanWorldPersist.RequestFlush();
                    if (!_clanWorldPersist.WaitFlush(clanFlush, clanRemaining))
                        ZoneLog.Error("shutdown save: clan-world persist flush timed out");
                }
            }
        });
    }

    /// <summary>
    /// The closed shutdown list from issue #984. Startup calls <see cref="ShutdownFlushRegistry.AssertComplete"/> so a
    /// new sidecar cannot be added without joining this registry.
    /// </summary>
    void RegisterStateShutdownFlushes()
    {
        _stateFlushes.Register(WorldStateSystems.BossSchedule, () => _bosses.Schedule.Save());
        _stateFlushes.Register(WorldStateSystems.SevenSigns, () => _sevenSigns.Engine.Save());
        _stateFlushes.Register(WorldStateSystems.Olympiad, () => _olympiad.Board.Save());
        _stateFlushes.Register(WorldStateSystems.Lottery, () => _lottery.Board.Save());
        _stateFlushes.Register(WorldStateSystems.RaidBossPoints, () => _raidBossPoints.Save());
        _stateFlushes.Register(WorldStateSystems.Punishment, () => _punishments.Save());
        _stateFlushes.Register(WorldStateSystems.MonsterRace, () => _monsterRace.Board.Save());
        _stateFlushes.Register(WorldStateSystems.FishingChampionship, () => _fishingChampionship.Board.Save());
        _stateFlushes.Register(WorldStateSystems.PcCafe, () => _pcCafe.Save());
        _stateFlushes.AssertComplete();
    }

    internal IReadOnlyList<string> StateFlushSystems => _stateFlushes.RegisteredSystems;

    internal IReadOnlyList<string> LastStateFlushFailures => _stateFlushes.LastFailures;

    internal void CloseCommandIngress(string reason) => _ingress.Close(reason);
}
