using Fineage.Accounts;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Geo.ZoneTypes;

namespace Fineage.Zone.World;

/// <summary>
/// Applies the zone-type registry: store, summon, restart, script, town respawn, tax, bookmark,
/// item-drop, derby, effect pulses, residence oust, and boss membership.
/// </summary>
public sealed partial class ZoneWorld
{
    ZoneTypeRegistry _zoneRules = ZoneTypeRegistry.Empty;

    internal ZoneTypeRegistry ZoneRules
    {
        get => _zoneRules;
        set
        {
            _zoneRules = value;
            InitEffectZoneRuntimes();
        }
    }

    readonly Dictionary<string, EffectZoneRuntime> _effectZoneRuntimes = new(StringComparer.Ordinal);
    readonly Dictionary<int, HashSet<string>> _effectZoneMembership = [];
    readonly List<EffectPulse> _effectZoneScratch = [];
    EffectZoneProfile? _effectZoneProfile;
    readonly Dictionary<int, string> _scriptZoneByPlayer = [];
    readonly Dictionary<int, long> _hallOustSince = [];
    readonly HashSet<int> _dangerPlayers = [];
    readonly HashSet<int> _missingEffectSkills = [];
    long _ruleZoneEpochMs;
    /// <summary>Last <see cref="TickRuleZones"/> time; arms new effect timers in tests that call <see cref="AdvanceRuleZones"/>.</summary>
    long _effectZoneScheduleClockMs;

    sealed class EffectZoneRuntime
    {
        public required EffectPulse Pulse { get; init; }
        public HashSet<int> Occupants { get; } = [];
        public long NextFireMs;
        public bool Armed;
    }

    void InitRuleZones()
    {
        ZoneRules = ZoneTypeRegistry.SharedDefault;
        // Every skill condition names a zone the datapack actually defines: an id with no row can never hold, so the
        // hole has to fail boot here instead of answering false once per cast (Mobius registers all zones up front).
        SkillZoneConditionValidator.RequireKnownZoneIds(_game.Skills, ZoneRules);
        _ruleZoneEpochMs = NowUnixMs();
    }

    void InitEffectZoneRuntimes()
    {
        _effectZoneRuntimes.Clear();
        _effectZoneMembership.Clear();
        _effectZoneProfile = ZoneRules.Profile<EffectZoneProfile>();
        foreach (var pulse in _effectZoneProfile.Zones)
        {
            if (pulse.Disabled)
                continue;
            _effectZoneRuntimes[pulse.ZoneName] = new EffectZoneRuntime { Pulse = pulse };
        }
    }

    void ForgetRuleZoneState(int objectId)
    {
        if (_effectZoneMembership.Remove(objectId, out var zones))
        {
            foreach (var name in zones)
                LeaveEffectZoneById(objectId, name);
        }

        _scriptZoneByPlayer.Remove(objectId);
        _hallOustSince.Remove(objectId);
        _dangerPlayers.Remove(objectId);
        ForgetBossZoneTracking(objectId);
    }

    void UpdateRuleZoneState(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player)
            return;
        var flags = ZoneRules.Query(entity.X, entity.Y, entity.Z, entity.Race);
        string script = flags.ScriptZone ?? "";
        _scriptZoneByPlayer.TryGetValue(entity.ObjectId, out var previous);
        previous ??= "";
        if (!string.Equals(previous, script, StringComparison.Ordinal))
        {
            if (previous.Length > 0)
                ZoneLog.Info($"[zone] script exit obj={entity.ObjectId} name={previous}");
            if (script.Length > 0)
                ZoneLog.Info($"[zone] script enter obj={entity.ObjectId} name={script}");
            if (script.Length == 0)
                _scriptZoneByPlayer.Remove(entity.ObjectId);
            else
                _scriptZoneByPlayer[entity.ObjectId] = script;
        }

        bool danger = flags.InDanger;
        bool was = _dangerPlayers.Contains(entity.ObjectId);
        if (danger == was)
            return;
        if (danger)
            _dangerPlayers.Add(entity.ObjectId);
        else
            _dangerPlayers.Remove(entity.ObjectId);
        FanoutNetEtcStatus(entity);
    }

    internal bool InDangerArea(ZoneEntity player) => _dangerPlayers.Contains(player.ObjectId);

    internal string? BookmarkUseError(ZoneEntity player)
    {
        if (!ZoneRules.Query(player.X, player.Y, player.Z, player.Race).BlocksBookmark)
            return null;
        ZoneLog.Info($"[zone] bookmark refused obj={player.ObjectId} at {player.X},{player.Y},{player.Z}");
        return "bookmark_zone";
    }

    void ApplyNoRestartOnLogin(ZoneEntity entity, DateTimeOffset? lastAccess)
    {
        var flags = ZoneRules.Query(entity.X, entity.Y, entity.Z, entity.Race);
        if (!flags.BlocksRestart)
            return;
        if (lastAccess is not { } access || access == default)
        {
            ZoneLog.Error($"[zone] NoRestartZone login obj={entity.ObjectId} missing LastAccess");
            return;
        }

        long now = NowUnixMs();
        long offlineMs = now - access.ToUnixTimeMilliseconds();
        long uptimeMs = now - _ruleZoneEpochMs;
        if (flags.RestartTimeMs <= 0 || offlineMs <= flags.RestartTimeMs || uptimeMs <= flags.RestartAllowedMs)
            return;
        var point = MapRegionTown(entity);
        ZoneLog.Info(
            $"[zone] NoRestartZone login oust obj={entity.ObjectId} offlineMs={offlineMs} -> {point.X},{point.Y},{point.Z}");
        Relocate(entity, point.X, point.Y, point.Z);
    }

    (int X, int Y, int Z) TownDestination(ZoneEntity player)
    {
        var flags = ZoneRules.Query(player.X, player.Y, player.Z, player.Race);
        if (flags.RespawnRaceMissing)
            ZoneLog.Error($"[zone] RespawnZone '{flags.RespawnZone}' has no point for race {player.Race}");
        else if (!string.IsNullOrEmpty(flags.RespawnPoint))
        {
            if (ResolveRespawnPoint(flags.RespawnPoint, player) is { } point)
                return point;
            ZoneLog.Error(
                $"[zone] respawn point '{flags.RespawnPoint}' missing from map-regions.json (zone {flags.RespawnZone})");
        }

        return MapRegionTown(player);
    }

    (int X, int Y, int Z)? ResolveRespawnPoint(string pointName, ZoneEntity player)
    {
        var region = _mapRegions.ByName(pointName);
        if (region == null)
            return null;
        string? race = ZoneRaces.Name(player.Race);
        if (race != null && region.BannedRace.TryGetValue(race, out var banned) && !string.IsNullOrEmpty(banned))
        {
            var alt = _mapRegions.ByName(banned);
            if (alt == null)
            {
                ZoneLog.Error($"[zone] respawn banned race {race} point '{banned}' missing from map-regions.json");
                return null;
            }

            region = alt;
        }

        try
        {
            var spawn = region.ResolveRespawn(player.Karma, Rng(_respawnRandom, player));
            return (spawn.X, spawn.Y, spawn.Z);
        }
        catch (InvalidDataException ex)
        {
            ZoneLog.Error($"[zone] respawn point '{pointName}' {ex.Message}");
            return null;
        }
    }

    (int X, int Y, int Z) MapRegionTown(ZoneEntity player)
    {
        var point = _mapRegions.ResolveTownRespawn(player.X, player.Y, player.Karma, Rng(_respawnRandom, player));
        return (point.X, point.Y, point.Z);
    }

    int TaxCastleAt(int x, int y, int z)
    {
        var flags = ZoneRules.Query(x, y, z, race: 0);
        if (flags.TownTaxCastleId > 0)
            return flags.TownTaxCastleId;
        return flags.TaxCastleId;
    }

    void TickRuleZones(long nowUnixMs)
    {
        _effectZoneScheduleClockMs = nowUnixMs;
        TickScheduledEffectZones(nowUnixMs);
        var halls = ZoneRules.Profile<ResidenceHallTeleportZoneProfile>();
        foreach (var entity in Players())
        {
            if (entity.Session == null || entity.CurHp <= 0)
                continue;
            TickHallOust(entity, halls, nowUnixMs);
        }
    }

    internal void UpdateEffectZoneMembership(ZoneEntity entity)
    {
        if (_effectZoneRuntimes.Count == 0 || _effectZoneProfile == null)
            return;
        if (entity.Kind == ZoneEntityKind.GroundItem)
            return;

        _effectZoneScratch.Clear();
        _effectZoneProfile.CollectForEntity(entity, entity.X, entity.Y, entity.Z, _effectZoneScratch);
        var inside = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _effectZoneScratch.Count; i++)
            inside.Add(_effectZoneScratch[i].ZoneName);

        _effectZoneMembership.TryGetValue(entity.ObjectId, out var previous);
        previous ??= [];
        if (inside.SetEquals(previous))
            return;

        foreach (var name in previous)
        {
            if (!inside.Contains(name))
                LeaveEffectZone(entity, name);
        }

        foreach (var name in inside)
        {
            if (!previous.Contains(name))
                EnterEffectZone(entity, name);
        }

        if (inside.Count == 0)
            _effectZoneMembership.Remove(entity.ObjectId);
        else
            _effectZoneMembership[entity.ObjectId] = inside;
    }

    void EnterEffectZone(ZoneEntity entity, string zoneName)
    {
        if (!_effectZoneRuntimes.TryGetValue(zoneName, out var runtime))
            return;
        bool wasEmpty = runtime.Occupants.Count == 0;
        runtime.Occupants.Add(entity.ObjectId);
        if (wasEmpty)
        {
            long now = _effectZoneScheduleClockMs > 0 ? _effectZoneScheduleClockMs : NowUnixMs();
            runtime.Armed = true;
            runtime.NextFireMs = now + runtime.Pulse.InitialDelayMs;
        }
    }

    void LeaveEffectZone(ZoneEntity entity, string zoneName)
    {
        LeaveEffectZoneById(entity.ObjectId, zoneName);
        if (_effectZoneRuntimes.TryGetValue(zoneName, out var runtime) && runtime.Pulse.RemoveOnExit)
            RemoveEffectPulse(entity, runtime.Pulse);
    }

    void LeaveEffectZoneById(int objectId, string zoneName)
    {
        if (_effectZoneRuntimes.TryGetValue(zoneName, out var runtime))
            runtime.Occupants.Remove(objectId);
    }

    void TickScheduledEffectZones(long nowUnixMs)
    {
        if (_effectZoneRuntimes.Count == 0)
            return;
        foreach (var runtime in _effectZoneRuntimes.Values)
        {
            if (runtime.Occupants.Count == 0)
            {
                if (runtime.Armed)
                {
                    runtime.Armed = false;
                    runtime.NextFireMs = 0;
                }

                continue;
            }

            if (!runtime.Armed)
            {
                runtime.Armed = true;
                runtime.NextFireMs = nowUnixMs + runtime.Pulse.InitialDelayMs;
                continue;
            }

            if (nowUnixMs < runtime.NextFireMs)
                continue;

            runtime.NextFireMs = nowUnixMs + runtime.Pulse.ReuseMs;
            FireEffectZonePulse(runtime, nowUnixMs);
        }
    }

    void FireEffectZonePulse(EffectZoneRuntime runtime, long nowUnixMs)
    {
        var pulse = runtime.Pulse;
        var ids = runtime.Occupants.ToArray();
        for (int i = 0; i < ids.Length; i++)
        {
            if (!_byId.TryGetValue(ids[i], out var entity))
            {
                runtime.Occupants.Remove(ids[i]);
                continue;
            }

            if (entity.Dead)
                continue;
            if (!pulse.Shape.Contains(entity.X, entity.Y, entity.Z))
                continue;
            if (!EffectZoneTargets.IsAffected(pulse.Target, entity))
                continue;
            if (pulse.MinLevel > 0 && entity.Kind == ZoneEntityKind.Player && entity.Level < pulse.MinLevel)
                continue;
            if (pulse.Chance < 100 && Rng(_serviceRandom, entity).Next(100) >= pulse.Chance)
                continue;
            ApplyEffectPulse(entity, pulse, nowUnixMs);
        }
    }

    bool EffectZoneSkillConditionsMet(ZoneEntity self, SkillDefinition template, int skillId)
    {
        if (self.Kind == ZoneEntityKind.Player && self.Session != null)
            return SkillCastConditionsMet(self.Session, self, self, template, skillId, out _, out _);
        if (self.Summon != null && OwnerOf(self) is { Session: not null } owner)
            return SkillCastConditionsMet(owner.Session, owner, self, template, skillId, out _, out _);
        return template.CastConditionBlocks.Count == 0 && template.UsingKinds.Length == 0;
    }

    void ApplyEffectPulse(ZoneEntity entity, EffectPulse pulse, long nowUnixMs)
    {
        foreach (var skill in pulse.Skills)
        {
            var template = _game.Skills.Find(skill.SkillId);
            if (template == null)
            {
                if (_missingEffectSkills.Add(skill.SkillId))
                    ZoneLog.Error(
                        $"[zone] EffectZone '{pulse.ZoneName}' skillId={skill.SkillId} missing from {SkillCatalog.FileName} — not applied");
                continue;
            }

            if (!template.TryLevelData(skill.Level, out var levelData))
            {
                ZoneLog.Error($"[zone] EffectZone '{pulse.ZoneName}' skillId={skill.SkillId} missing level {skill.Level} — not applied");
                continue;
            }

            if (entity.Abnormals.Any(a => a.Id == skill.SkillId))
                continue;
            if (!EffectZoneSkillConditionsMet(entity, template, skill.SkillId))
                continue;
            ApplyAbnormalFromSkill(
                template,
                levelData,
                entity,
                nowUnixMs,
                attacker: entity,
                force: pulse.BypassConditions || !template.IsDebuff);
        }
    }

    void RemoveEffectPulse(ZoneEntity entity, EffectPulse pulse)
    {
        var ids = pulse.Skills.Select(s => s.SkillId).ToHashSet();
        if (entity.Abnormals.RemoveAll(a => ids.Contains(a.Id)) > 0)
            FanoutAbnormal(entity);
    }

    void TickHallOust(ZoneEntity entity, ResidenceHallTeleportZoneProfile halls, long nowUnixMs)
    {
        if (!halls.TrySpot(entity.X, entity.Y, entity.Z, out var spot) || !spot.Hall)
        {
            _hallOustSince.Remove(entity.ObjectId);
            return;
        }

        var hall = _chSiege.Board.Find(spot.ResidenceId);
        if (hall is not { InProgress: true })
        {
            _hallOustSince.Remove(entity.ObjectId);
            return;
        }

        if (!_hallOustSince.TryGetValue(entity.ObjectId, out long since))
        {
            _hallOustSince[entity.ObjectId] = nowUnixMs;
            return;
        }

        if (nowUnixMs - since < 30_000)
            return;
        if (spot.Spawns.Length == 0)
        {
            ZoneLog.Error($"[zone] ResidenceHallTeleportZone '{spot.ZoneName}' missing spawn — oust not applied");
            return;
        }

        var dest = spot.Spawns[Rng(_serviceRandom, entity).Next(spot.Spawns.Length)];
        _hallOustSince.Remove(entity.ObjectId);
        ZoneLog.Info($"[zone] residence hall oust obj={entity.ObjectId} hall={spot.ResidenceId} -> {dest.X},{dest.Y},{dest.Z}");
        Relocate(entity, dest.X, dest.Y, dest.Z);
    }

    internal void AdvanceRuleZones(long nowUnixMs)
    {
        using (_affinity.Step())
            TickRuleZones(nowUnixMs);
    }
}
