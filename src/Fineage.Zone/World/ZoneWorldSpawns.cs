using Fineage.Protocol;
using Fineage.Zone.Shops;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly SpawnCatalog _spawnCatalog;
    readonly string _activeMapId;
    readonly bool _includeEnabledMaps;
    readonly Fineage.Zone.Time.IZoneTime _clock;
    readonly Dictionary<int, SpawnSlotState> _spawnSlots = [];
    /// <summary>Due-ordered respawn index so <see cref="TickSpawns"/> does not scan every slot (B10).</summary>
    readonly SortedSet<(long DueUnixMs, int ObjectId)> _spawnDue = [];

    sealed class SpawnSlotState
    {
        public required SpawnNpcDefinition Definition { get; init; }
        public required string MapId { get; init; }
        public DateTimeOffset? RespawnAt { get; set; }
    }

    void BootstrapSpawns()
    {
        var maps = new List<SpawnMapDefinition>();
        var whitelist = ZoneMapFilter.Maps;
        if (whitelist.Count > 0)
        {
            foreach (string id in whitelist)
            {
                if (!_spawnCatalog.Maps.TryGetValue(id, out var map))
                    throw new InvalidOperationException($"FINEAGE_ZONE_MAPS references unknown spawn map '{id}'.");
                maps.Add(map);
            }
        }
        else if (_includeEnabledMaps)
        {
            foreach (var map in _spawnCatalog.Maps.Values.OrderBy(map => map.MapId, StringComparer.Ordinal))
            {
                if (!map.Enabled)
                    continue;
                maps.Add(map);
            }
            if (maps.Count == 0)
                throw new InvalidOperationException("No enabled spawn maps in datapack.");
        }
        else
        {
            // Explicit single-map mode (FINEAGE_ZONE_INCLUDE_ENABLED_MAPS=0 or tests). Active id defaults to
            // SmokeMapId only when the caller opted out of the full world — never the hosted default.
            var active = _spawnCatalog.GetMap(_activeMapId);
            if (!active.Enabled)
                throw new InvalidOperationException($"Active spawn map '{_activeMapId}' is disabled in datapack.");
            maps.Add(active);
        }

        foreach (string id in ZoneMapFilter.ExtraMaps)
        {
            if (!_spawnCatalog.Maps.TryGetValue(id, out var extra))
                throw new InvalidOperationException($"FINEAGE_ZONE_EXTRA_MAPS references unknown spawn map '{id}'.");
            if (!maps.Any(m => string.Equals(m.MapId, extra.MapId, StringComparison.Ordinal)))
                maps.Add(extra);
        }

        var bounds = ZoneMapFilter.BoundsList;
        _spawnPeriodNight = IsNight;
        foreach (var map in maps)
        {
            foreach (var def in map.Npcs)
            {
                if (!ZoneMapFilter.Contains(bounds, def.X, def.Y))
                    continue;
                if (_spawnSlots.ContainsKey(def.ObjectId))
                    throw new InvalidOperationException($"Duplicate spawn object id {def.ObjectId}.");
                _spawnSlots.Add(def.ObjectId, new SpawnSlotState { Definition = def, MapId = map.MapId });
                if (SpawnPeriodActive(def))
                    MaterializeSpawn(def, map.MapId);
            }
        }
    }

    void ScheduleRespawn(int objectId)
    {
        if (!_spawnSlots.TryGetValue(objectId, out var slot))
            return;

        // Mobius Spawn.decreaseCount stores an absolute deadline (System.currentTimeMillis() + delay) in the
        // in-memory RespawnTaskManager. The deadline is absolute, and #983 measures it on the simulation clock so a
        // wall jump cannot move it. It is deliberately not restored across a restart: BootstrapSpawns re-runs the
        // Mobius Spawn.init path and the boot spawn table is authoritative (see docs/architecture/time-model.md).
        int delaySeconds = MobSpawnRespawn.ComputeDelaySeconds(
            slot.Definition.RespawnDelaySeconds,
            slot.Definition.RespawnRandomSeconds,
            _spawnRandom.For(_regions.RegionOf(0, slot.Definition.X, slot.Definition.Y)));

        ClearSpawnDue(slot);
        var at = DateTimeOffset.FromUnixTimeMilliseconds(NowUnixMs()).AddSeconds(delaySeconds);
        slot.RespawnAt = at;
        _spawnDue.Add((at.ToUnixTimeMilliseconds(), objectId));
    }

    void ClearSpawnDue(SpawnSlotState slot)
    {
        if (slot.RespawnAt is not { } at)
            return;
        _spawnDue.Remove((at.ToUnixTimeMilliseconds(), slot.Definition.ObjectId));
        slot.RespawnAt = null;
    }

    void TickSpawns()
    {
        long nowMs = NowUnixMs();
        while (_spawnDue.Count > 0)
        {
            var first = _spawnDue.Min;
            if (first.DueUnixMs > nowMs)
                break;
            _spawnDue.Remove(first);
            if (!_spawnSlots.TryGetValue(first.ObjectId, out var slot))
                continue;
            if (slot.RespawnAt is not { } at || at.ToUnixTimeMilliseconds() != first.DueUnixMs)
                continue;

            if (_byId.ContainsKey(slot.Definition.ObjectId))
            {
                ClearSpawnDue(slot);
                continue;
            }

            ClearSpawnDue(slot);
            if (!SpawnPeriodActive(slot.Definition))
                continue;
            MaterializeSpawn(slot.Definition, slot.MapId);
            if (_byId.TryGetValue(slot.Definition.ObjectId, out var npc))
                FanoutNewNpc(npc);
        }
    }

    internal void FanoutSpawnedNpc(ZoneEntity npc)
    {
        using (_affinity.Step())
            FanoutNewNpc(npc);
    }

    [ThreadStatic] static List<int>? t_fanoutVisibleScratch;

    void FanoutNewNpc(ZoneEntity npc)
    {
        var visible = t_fanoutVisibleScratch ??= [];
        visible.Clear();
        _aoi.CollectVisible(npc.ObjectId, visible);
        foreach (int id in visible)
        {
            if (!_byId.TryGetValue(id, out var player) || player.Kind != ZoneEntityKind.Player || player.Session == null)
                continue;
            if (!_aoi.CanSee(player.ObjectId, npc.ObjectId))
                continue;
            if (!player.Knownlist.Add(npc.ObjectId))
                continue;
            TrackWatcher(player.ObjectId, npc.ObjectId);
            // Watcher must exist before TrackThink: NpcRegionAwake gates on AnyLivePlayerWatching (Mobius
            // WorldRegion.startAITask for attackables in an active region after Spawn.doSpawn → onSpawn).
            TrackThink(npc);
            // Net clients: the respawn was added to the knownlist here, so the next move refresh sees no diff and
            // the mob stayed invisible until the player left and re-entered view ("mobs appear late"). Push the
            // EntitySpawn now, like Mobius Spawn.doSpawn → broadcast NpcInfo to the region.
            NetBridge?.FanoutKnownlistDiff(player.ObjectId, [npc.ObjectId], []);
        }
    }

    /// <summary>Test hook: despawn an NPC (corpse decay path) so its respawn timer starts.</summary>
    internal void DespawnNpcNow(int objectId) => RunSpawnTestHook(() =>
    {
        if (_byId.TryGetValue(objectId, out var npc))
            DespawnNpc(npc);
    });

    /// <summary>Test hook: advance respawn timers without waiting on the simulation loop.</summary>
    internal void AdvanceSpawnSystem() => RunSpawnTestHook(() =>
    {
        TickDayNightSpawns();
        TickCorpseDecay(NowUnixMs());
        TickSpawns();
    });

    /// <summary>Number of NPC spawn slots waiting on an absolute respawn deadline (test evidence).</summary>
    internal int PendingSpawnRespawnCount => _spawnDue.Count;

    /// <summary>The absolute respawn deadline of a slot, or null when it is alive / not scheduled (test evidence).</summary>
    internal long? SpawnRespawnDueUnixMs(int objectId) =>
        _spawnSlots.TryGetValue(objectId, out var slot) ? slot.RespawnAt?.ToUnixTimeMilliseconds() : null;

    internal bool TryGetSpawnTerritory(int objectId, out SpawnTerritoryDefinition? territory)
    {
        if (_spawnSlots.TryGetValue(objectId, out var slot) && slot.Definition.SpawnTerritory is { } poly)
        {
            territory = poly;
            return true;
        }

        territory = null;
        return false;
    }

    bool OutsideSpawnTerritory(ZoneEntity npc) =>
        TryGetSpawnTerritory(npc.ObjectId, out var territory) &&
        territory != null &&
        !SpawnTerritoryPlacement.Contains(territory, npc.X, npc.Y);

    internal bool MustReturnHome(ZoneEntity npc) => DriftedBeyondMaxRange(npc) || OutsideSpawnTerritory(npc);

    /// <summary>
    /// Runs a spawn test hook at the time the next production step would see, pinned like a real stage. Without the pin
    /// <see cref="NowUnixMs"/> falls back to the wall clock outside a step, which would make a wall jump look like
    /// simulation progress and hide the very bug the hooks are used to test.
    /// </summary>
    void RunSpawnTestHook(Action body)
    {
        long wallUnixMs = WallNow().ToUnixTimeMilliseconds();
        long nowUnixMs = _simulationClock.SimulationNowUnixMs(wallUnixMs);
        long tick = _simulationClock.TickAt(nowUnixMs);
        var context = new TickContext(tick, _simulationClock.TimeOf(tick), wallUnixMs);
        using (_affinity.Step())
        using (_simulationClock.Pin(context))
            body();
    }

    /// <summary>
    /// Mobius puts <c>isSuicideAttack</c> skills only in <c>AISkillScope.SUICIDE</c>, not GENERAL/ATTACK.
    /// Fineage <c>aiSkills</c> still list Death Bomb — strip those ids when suicide scope is present.
    /// </summary>
    static IReadOnlyList<Fineage.Zone.Npcs.NpcAiSkill>? FilterAttackSkills(
        IReadOnlyList<Fineage.Zone.Npcs.NpcAiSkill>? attack,
        IReadOnlyList<Fineage.Zone.Npcs.NpcAiSupportSkill>? suicide)
    {
        if (attack is not { Count: > 0 } || suicide is not { Count: > 0 })
            return attack;
        var ban = new HashSet<int>();
        foreach (var s in suicide)
            ban.Add(s.SkillId);
        var kept = attack.Where(a => !ban.Contains(a.SkillId)).ToList();
        return kept.Count > 0 ? kept : null;
    }
}
