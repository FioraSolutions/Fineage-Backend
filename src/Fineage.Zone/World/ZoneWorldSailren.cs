using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Zone.Bosses;
using Fineage.Zone.PrimevalIsle;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>aCis Interlude C6 <c>Sailren</c> nest entry, boss-zone admission, and wave spawns (#1734 PR8).</summary>
public sealed partial class ZoneWorld
{
    enum SailrenPendingTimerKind
    {
        None,
        SpawnVelociraptors,
        SpawnSailren,
        CleanupNest
    }

    sealed class SailrenNestRun
    {
        public long FightTimeoutAtMs;
        public long TimerDueMs;
        public SailrenPendingTimerKind Pending = SailrenPendingTimerKind.None;
        public int VelociraptorKills;
        public HashSet<int> EncounterMobObjectIds = [];
    }

    SailrenNestRun? _sailrenNest;

    string? SailrenBypass(ZoneSession session, ZoneEntity player, ZoneEntity npc, string scriptEvent)
    {
        if (npc.NpcId != SailrenMechanicsCatalog.StatueNpcId)
            return FinishUnhandledScriptPage(session, player, npc, "Sailren", scriptEvent, "wrong npc");

        string evt = (scriptEvent ?? "").Trim();
        if (evt.Length == 0)
            return null;
        if (evt.Equals("enter", StringComparison.OrdinalIgnoreCase))
            return SailrenTryEnter(session, player, npc);
        if (evt.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || evt.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            return SendNpcScriptFolderPage(session, player, npc, "sailren", evt);
        return FinishUnhandledScriptPage(session, player, npc, "Sailren", evt, "unknown event");
    }

    string? SailrenTryEnter(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        if (_party.Of(player.ObjectId) is not { } party)
            return SendNpcScriptFolderPage(session, player, npc, "sailren", "32109-01.html");

        if (!_bosses.Schedule.TryView(SailrenMechanicsCatalog.BossNpcId, out var bossView))
        {
            ZoneLog.Error($"[sailren] boss {SailrenMechanicsCatalog.BossNpcId} missing from boss schedule");
            SendScriptUnavailable(session, player, npc);
            return null;
        }

        if (bossView.Status == BossLifeStatus.Dead)
            return SendNpcScriptFolderPage(session, player, npc, "sailren", "32109-04.html");
        if (_sailrenNest != null || bossView.Status == BossLifeStatus.Fighting)
            return SendNpcScriptFolderPage(session, player, npc, "sailren", "32109-05.html");
        if (party.LeaderObjectId != player.ObjectId)
            return SendNpcScriptFolderPage(session, player, npc, "sailren", "32109-03.html");

        if (player.Inventory?.CountOf(SailrenMechanicsCatalog.GazkhItemId) < 1)
            return SendNpcScriptFolderPage(session, player, npc, "sailren", "32109-02.html");

        if (!NpcScriptConsumeItem(session, player, SailrenMechanicsCatalog.GazkhItemId, 1, LedgerTxKind.QuestReward))
            return null;

        long now = NowUnixMs();
        _sailrenNest = new SailrenNestRun
        {
            FightTimeoutAtMs = now + SailrenMechanicsCatalog.FightTimeoutMs,
            TimerDueMs = now + SailrenMechanicsCatalog.FirstWaveDelayMs,
            Pending = SailrenPendingTimerKind.SpawnVelociraptors
        };
        _bosses.Schedule.TrySetLifeStatus(SailrenMechanicsCatalog.BossNpcId, BossLifeStatus.Fighting);
        if (_bosses.Catalog.TryGet(SailrenMechanicsCatalog.BossNpcId, out var bossDef)
            && _byId.TryGetValue(bossDef.ObjectId, out var openWorldBoss))
            DespawnNpc(openWorldBoss);

        TeleportSailrenParty(party, player);
        return null;
    }

    void TeleportSailrenParty(Party.ZoneParty party, ZoneEntity leader)
    {
        foreach (int memberId in party.MemberIds)
        {
            if (!_byId.TryGetValue(memberId, out var member) || member.Session == null || member.Dead)
                continue;
            if (memberId != party.LeaderObjectId
                && Distance3D(member, leader) > SailrenMechanicsCatalog.PartyEntryRadius)
                continue;
            BossZoneAllowPlayerEntry(SailrenMechanicsCatalog.BossZoneId, member, durationSeconds: 60);
            Relocate(
                member,
                SailrenMechanicsCatalog.NestTeleportX,
                SailrenMechanicsCatalog.NestTeleportY,
                SailrenMechanicsCatalog.NestTeleportZ);
        }
    }

    void TickSailrenEncounter(long nowUnixMs)
    {
        if (_sailrenNest == null)
            return;

        if (nowUnixMs >= _sailrenNest.FightTimeoutAtMs)
        {
            CleanupSailrenNest(nowUnixMs, restoreBossAlive: true);
            return;
        }

        if (_sailrenNest.Pending == SailrenPendingTimerKind.None || nowUnixMs < _sailrenNest.TimerDueMs)
            return;

        var pending = _sailrenNest.Pending;
        _sailrenNest.Pending = SailrenPendingTimerKind.None;
        switch (pending)
        {
            case SailrenPendingTimerKind.SpawnVelociraptors:
                SpawnSailrenVelociraptorWave();
                break;
            case SailrenPendingTimerKind.SpawnSailren:
                SpawnSailrenBoss();
                break;
            case SailrenPendingTimerKind.CleanupNest:
                CleanupSailrenNest(nowUnixMs, restoreBossAlive: false);
                break;
        }
    }

    void TrySailrenOnNpcDeath(ZoneEntity npc, ZoneEntity? killer)
    {
        if (_sailrenNest == null || !_sailrenNest.EncounterMobObjectIds.Contains(npc.ObjectId))
            return;

        _sailrenNest.EncounterMobObjectIds.Remove(npc.ObjectId);
        switch (npc.NpcId)
        {
            case SailrenMechanicsCatalog.VelociraptorNpcId:
                _sailrenNest.VelociraptorKills++;
                if (_sailrenNest.VelociraptorKills >= SailrenMechanicsCatalog.VelociraptorWaveCount)
                {
                    _sailrenNest.VelociraptorKills = 0;
                    SpawnSailrenWaveMob(SailrenMechanicsCatalog.PterosaurNpcId, killer);
                }
                break;
            case SailrenMechanicsCatalog.PterosaurNpcId:
                SpawnSailrenWaveMob(SailrenMechanicsCatalog.TyrannosaurusNpcId, killer);
                break;
            case SailrenMechanicsCatalog.TyrannosaurusNpcId:
                _sailrenNest.Pending = SailrenPendingTimerKind.SpawnSailren;
                _sailrenNest.TimerDueMs = NowUnixMs() + SailrenMechanicsCatalog.SailrenSpawnDelayMs;
                break;
            case SailrenMechanicsCatalog.BossNpcId:
                _sailrenNest.Pending = SailrenPendingTimerKind.CleanupNest;
                _sailrenNest.TimerDueMs = NowUnixMs() + SailrenMechanicsCatalog.PostBossCleanupMs;
                break;
        }
    }

    void SpawnSailrenVelociraptorWave()
    {
        for (int i = 0; i < SailrenMechanicsCatalog.VelociraptorWaveCount; i++)
        {
            int x = SailrenMechanicsCatalog.WaveSpawnX + Random.Shared.Next(-SailrenMechanicsCatalog.WaveSpawnSpread,
                SailrenMechanicsCatalog.WaveSpawnSpread);
            int y = SailrenMechanicsCatalog.WaveSpawnY + Random.Shared.Next(-SailrenMechanicsCatalog.WaveSpawnSpread,
                SailrenMechanicsCatalog.WaveSpawnSpread);
            SpawnSailrenWaveMob(SailrenMechanicsCatalog.VelociraptorNpcId, null, x, y, SailrenMechanicsCatalog.WaveSpawnZ);
        }
    }

    void SpawnSailrenBoss()
    {
        if (_sailrenNest == null)
            return;

        foreach (int id in _sailrenNest.EncounterMobObjectIds.ToArray())
        {
            if (!_byId.TryGetValue(id, out var mob) || mob.Kind != ZoneEntityKind.Npc)
                continue;
            if (mob.NpcId is SailrenMechanicsCatalog.VelociraptorNpcId or SailrenMechanicsCatalog.PterosaurNpcId
                or SailrenMechanicsCatalog.TyrannosaurusNpcId)
                DespawnNpc(mob);
        }

        _sailrenNest.EncounterMobObjectIds.Clear();
        if (!_bosses.Catalog.TryGet(SailrenMechanicsCatalog.BossNpcId, out var definition))
        {
            ZoneLog.Error($"[sailren] boss definition missing for npc {SailrenMechanicsCatalog.BossNpcId}");
            return;
        }

        if (_byId.TryGetValue(definition.ObjectId, out var existing))
            DespawnNpc(existing);

        if (!NpcMaterializeCatalog.ById.TryGetValue(definition.NpcId, out var template))
        {
            ZoneLog.Error($"[sailren] npc template missing for boss {definition.NpcId}");
            return;
        }

        var row = SpawnCatalog.FromTemplate(
            definition.ObjectId,
            template,
            SailrenMechanicsCatalog.SailrenSpawnX,
            SailrenMechanicsCatalog.SailrenSpawnY,
            SailrenMechanicsCatalog.SailrenSpawnZ,
            definition.Heading,
            name: definition.Name,
            maxHp: definition.MaxHp,
            attackable: definition.Attackable,
            runSpeed: definition.RunSpeed,
            walkSpeed: definition.WalkSpeed);
        MaterializeNpc(row, mapId: null, definition.MaxHp, definition.MaxMp);
        var sailren = _byId[definition.ObjectId];
        _sailrenNest.EncounterMobObjectIds.Add(sailren.ObjectId);
        FanoutNewNpc(sailren);
    }

    ZoneEntity SpawnSailrenWaveMob(int npcId, ZoneEntity? aggro, int? x = null, int? y = null, int? z = null)
    {
        int sx = x ?? SailrenMechanicsCatalog.WaveSpawnX;
        int sy = y ?? SailrenMechanicsCatalog.WaveSpawnY;
        int sz = z ?? SailrenMechanicsCatalog.WaveSpawnZ;
        var mob = SpawnMonsterAt(npcId, sx, sy, sz);
        _sailrenNest!.EncounterMobObjectIds.Add(mob.ObjectId);
        if (aggro != null)
            AddHate(mob, aggro, hate: 10_000);
        return mob;
    }

    void CleanupSailrenNest(long nowUnixMs, bool restoreBossAlive)
    {
        if (_sailrenNest == null)
            return;

        foreach (int objectId in _sailrenNest.EncounterMobObjectIds.ToArray())
        {
            if (_byId.TryGetValue(objectId, out var mob) && mob.Kind == ZoneEntityKind.Npc)
                DespawnNpc(mob);
        }

        _sailrenNest = null;
        if (restoreBossAlive)
            _bosses.Schedule.TrySetLifeStatus(SailrenMechanicsCatalog.BossNpcId, BossLifeStatus.Alive);
    }

    /// <summary>Test hook: run Sailren nest timers at the kit clock.</summary>
    internal void AdvanceSailrenEncounter(long nowUnixMs) =>
        RunOnWorldThread(() => TickSailrenEncounter(nowUnixMs));

    internal bool SailrenNestActive => _sailrenNest != null;

    internal int SailrenEncounterMobCount => _sailrenNest?.EncounterMobObjectIds.Count ?? 0;
}