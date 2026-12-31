using Fineage.Zone.Geo.ZoneTypes;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>BossZone.java</c>: allow-list, onEnter oust, onExit disconnect grace, summon unsummon.
/// Entry is granted only via <see cref="BossZoneAllowPlayerEntry"/> from boss scripts (not from destination polygon).
/// </summary>
public sealed partial class ZoneWorld
{
    sealed class BossZoneAdmission
    {
        public readonly HashSet<int> Allowed = [];
        /// <summary>Millis until which the next zone enter is permitted; removed on successful enter.</summary>
        public readonly Dictionary<int, long> EntryExpiryMs = [];
    }

    readonly Dictionary<int, BossZoneAdmission> _bossZoneAdmission = [];
    readonly Dictionary<int, int> _lastBossZoneId = [];
    readonly HashSet<int> _bossOustPending = [];

    BossZoneProfile BossZones => ZoneRules.Profile<BossZoneProfile>();

    void ForgetBossZoneTracking(int objectId)
    {
        _lastBossZoneId.Remove(objectId);
        _bossOustPending.Remove(objectId);
    }

    /// <summary>aCis <c>allowPlayerEntry(Player, duration)</c> — duration in seconds before first enter.</summary>
    internal void BossZoneAllowPlayerEntry(int zoneId, ZoneEntity player, int durationSeconds)
    {
        if (player.Kind != ZoneEntityKind.Player || durationSeconds <= 0)
            return;
        if (!BossZones.TryGet(zoneId, out _))
        {
            ZoneLog.Error($"[boss-zone] allowPlayerEntry unknown zone id={zoneId} obj={player.ObjectId}");
            return;
        }

        var admit = AdmissionFor(zoneId);
        admit.Allowed.Add(player.ObjectId);
        admit.EntryExpiryMs[player.ObjectId] = NowUnixMs() + durationSeconds * 1000L;
        ZoneLog.Info($"[boss-zone] allow obj={player.ObjectId} zone={zoneId} durationSec={durationSeconds}");
    }

    /// <summary>aCis <c>allowPlayerEntry(int playerId)</c> after restart — uses zone InvadeTime.</summary>
    internal void BossZoneAllowPlayerEntryFromRestart(int zoneId, int playerObjectId)
    {
        if (!BossZones.TryGet(zoneId, out var def))
        {
            ZoneLog.Error($"[boss-zone] allowPlayerEntry(restart) unknown zone id={zoneId} obj={playerObjectId}");
            return;
        }

        if (def.InvadeTimeMs <= 0)
            return;
        var admit = AdmissionFor(zoneId);
        admit.Allowed.Add(playerObjectId);
        admit.EntryExpiryMs[playerObjectId] = NowUnixMs() + def.InvadeTimeMs;
    }

    /// <summary>aCis <c>oustAllPlayers</c> for boss scripts / schedules.</summary>
    internal IReadOnlyList<ZoneEntity> BossZoneOustAllPlayers(int zoneId)
    {
        if (!BossZones.TryGet(zoneId, out var def))
        {
            ZoneLog.Error($"[boss-zone] oustAllPlayers unknown zone id={zoneId}");
            return [];
        }

        var ousted = new List<ZoneEntity>();
        foreach (var entity in Players())
        {
            if (entity.Session == null || !def.Contains(entity.X, entity.Y, entity.Z))
                continue;
            if (OustBossZonePlayer(entity, def, reason: "oustAll"))
                ousted.Add(entity);
        }

        if (_bossZoneAdmission.TryGetValue(zoneId, out var admit))
        {
            admit.Allowed.Clear();
            admit.EntryExpiryMs.Clear();
        }

        return ousted;
    }

    BossZoneAdmission AdmissionFor(int zoneId)
    {
        if (!_bossZoneAdmission.TryGetValue(zoneId, out var admit))
            _bossZoneAdmission[zoneId] = admit = new BossZoneAdmission();
        return admit;
    }

    void UpdateBossZoneOnMove(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player)
            return;
        var current = BossZones.FindAt(entity.X, entity.Y, entity.Z);
        int currentId = current?.ZoneId ?? 0;
        _lastBossZoneId.TryGetValue(entity.ObjectId, out int previousId);
        if (previousId == currentId)
            return;

        if (previousId != 0 && BossZones.TryGet(previousId, out var left))
            OnBossZoneExit(entity, left, goingOffline: false);

        if (current != null)
            OnBossZoneEnter(entity, current);

        if (currentId == 0)
            _lastBossZoneId.Remove(entity.ObjectId);
        else
            _lastBossZoneId[entity.ObjectId] = currentId;
    }

    void OnBossZoneEnter(ZoneEntity player, BossZoneDef zone)
    {
        if (player.Session == null)
            return;
        if (_admin.IsGmAccount(player) || zone.InvadeTimeMs == 0)
            return;

        int id = player.ObjectId;
        var admit = AdmissionFor(zone.ZoneId);
        if (admit.Allowed.Contains(id))
        {
            if (admit.EntryExpiryMs.TryGetValue(id, out long entryUntil))
            {
                admit.EntryExpiryMs.Remove(id);
                if (entryUntil > NowUnixMs())
                    return;
                admit.Allowed.Remove(id);
            }
            else
                return; // already admitted inside (consumes expiry on first enter only)
        }

        _bossOustPending.Add(id);
        ZoneLog.Info($"[boss-zone] illegal enter obj={id} zone={zone.ZoneId} pending oust");
        BossZoneUnsummonIfNeeded(player, zone);
    }

    void OnBossZoneExit(ZoneEntity player, BossZoneDef zone, bool goingOffline)
    {
        if (_admin.IsGmAccount(player) || zone.InvadeTimeMs == 0)
            return;
        int id = player.ObjectId;
        var admit = AdmissionFor(zone.ZoneId);
        if (!admit.Allowed.Contains(id))
            return;

        if (goingOffline)
        {
            admit.EntryExpiryMs[id] = NowUnixMs() + zone.InvadeTimeMs;
            return;
        }

        if (admit.EntryExpiryMs.ContainsKey(id))
            return;
        admit.Allowed.Remove(id);
    }

    void BossZoneUnsummonIfNeeded(ZoneEntity player, BossZoneDef zone)
    {
        if (player.SummonObjectId != 0 && _byId.TryGetValue(player.SummonObjectId, out var summon))
        {
            if (zone.Contains(summon.X, summon.Y, summon.Z))
                UnsummonOnLeave(player);
        }
    }

    /// <summary>Call after <see cref="UpdateMoveEnvironment"/> (never relocate inside it).</summary>
    void TryFlushBossZoneOust(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player || entity.Session == null)
            return;
        if (!_bossOustPending.Remove(entity.ObjectId))
            return;

        var current = BossZones.FindAt(entity.X, entity.Y, entity.Z);
        if (current == null)
            return;

        if (_admin.IsGmAccount(entity) || current.InvadeTimeMs == 0)
            return;

        var admit = AdmissionFor(current.ZoneId);
        int id = entity.ObjectId;
        if (admit.Allowed.Contains(id))
        {
            if (!admit.EntryExpiryMs.TryGetValue(id, out long until) || until > NowUnixMs())
                return;
            admit.Allowed.Remove(id);
            admit.EntryExpiryMs.Remove(id);
        }

        OustBossZonePlayer(entity, current, reason: "illegal-enter");
    }

    bool OustBossZonePlayer(ZoneEntity player, BossZoneDef zone, string reason)
    {
        if (player.Session == null)
            return false;
        var dest = BossZoneOustDestination(player, zone);
        ZoneLog.Info(
            $"[boss-zone] oust obj={player.ObjectId} zone={zone.ZoneId} reason={reason} -> {dest.X},{dest.Y},{dest.Z}");
        Relocate(player, dest.X, dest.Y, dest.Z);
        return true;
    }

    (int X, int Y, int Z) BossZoneOustDestination(ZoneEntity player, BossZoneDef zone)
    {
        if (zone.HasFixedOust)
            return (zone.OustX!.Value, zone.OustY!.Value, zone.OustZ!.Value);
        return BossZoneTownDestination(player);
    }

    (int X, int Y, int Z) BossZoneTownDestination(ZoneEntity player)
    {
        var region = _mapRegions.At(player.X, player.Y) ?? _mapRegions.Fallback;
        if (player.Karma > 0)
        {
            var chaotic = region.ChaoticSpawn();
            if (chaotic != null)
                return (chaotic.X, chaotic.Y, chaotic.Z);
        }

        var point = _mapRegions.TownRespawn(player.X, player.Y, Rng(_respawnRandom, player));
        return (point.X, point.Y, point.Z);
    }

    void BossZoneOnLoginAfterEnter(ZoneEntity entity)
    {
        UpdateBossZoneOnMove(entity);
        TryFlushBossZoneOust(entity);
    }

    void BossZoneOnPlayerLogout(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player)
            return;
        if (_lastBossZoneId.TryGetValue(entity.ObjectId, out int zoneId)
            && BossZones.TryGet(zoneId, out var zone))
            OnBossZoneExit(entity, zone, goingOffline: true);
    }

    void BossZonePurgeExpiredAdmission(long nowUnixMs)
    {
        foreach (var (zoneId, admit) in _bossZoneAdmission)
        {
            if (admit.EntryExpiryMs.Count == 0)
                continue;
            var stale = new List<int>();
            foreach (var (playerId, until) in admit.EntryExpiryMs)
            {
                if (until >= nowUnixMs)
                    continue;
                stale.Add(playerId);
            }

            foreach (int playerId in stale)
            {
                admit.EntryExpiryMs.Remove(playerId);
                if (_lastBossZoneId.TryGetValue(playerId, out int lastId) && lastId == zoneId)
                    continue;
                admit.Allowed.Remove(playerId);
            }
        }
    }

    void BossZoneAfterEnvironmentUpdated(ZoneEntity entity)
    {
        TryFlushBossZoneOust(entity);
    }
}