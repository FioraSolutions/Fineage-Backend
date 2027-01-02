namespace Fineage.Zone.FourSepulchers;

/// <summary>
/// aCis Interlude C6 <c>FourSepulchersManager</c> hall cycle and progression state (#1734 PR10).
/// Pure rules + emitted effects; the world applies inventory, doors, teleports, and spawns.
/// </summary>
public sealed class FourSepulchersManager
{
    readonly FourSepulchersSettings _settings;
    readonly Dictionary<int, FourSepulchersHallState> _halls = new();
    FourSepulchersPhase _phase = FourSepulchersPhase.Cooldown;
    int _shadowLayoutIndex;
    readonly Random _jitter;

    public FourSepulchersManager(FourSepulchersSettings? settings = null, Random? jitter = null)
    {
        _settings = settings ?? FourSepulchersSettings.Default;
        _settings.Validate();
        _jitter = jitter ?? Random.Shared;
        foreach (int managerId in FourSepulchersCatalog.ManagerNpcIds)
            _halls[managerId] = new FourSepulchersHallState();
    }

    public FourSepulchersSettings Settings => _settings;
    public FourSepulchersPhase Phase => _phase;
    public int ShadowLayoutIndex => _shadowLayoutIndex;

    public FourSepulchersHallState Hall(int managerNpcId) => _halls[managerNpcId];

    public FourSepulchersPhase PhaseAt(DateTimeOffset wallUtc) =>
        FourSepulchersCycle.PhaseAt(wallUtc, _settings);

    /// <summary>Apply hourly phase transitions; returns world effects when the phase changes.</summary>
    public IReadOnlyList<FourSepulchersEffect> SyncPhase(DateTimeOffset wallUtc)
    {
        var next = PhaseAt(wallUtc);
        if (next == _phase)
            return [];
        var prior = _phase;
        _phase = next;
        _shadowLayoutIndex = FourSepulchersCycle.ShadowLayoutIndex(wallUtc);
        var effects = new List<FourSepulchersEffect> { new(FourSepulchersEffectKind.CloseAllDoors) };

        if (prior == FourSepulchersPhase.Attack || next == FourSepulchersPhase.Cooldown)
            effects.AddRange(BuildCooldownEffects());

        if (next == FourSepulchersPhase.Entry)
            ResetAllHalls(effects);

        return effects;
    }

    /// <summary>Force phase for deterministic tests (does not emit effects).</summary>
    public void ForcePhase(FourSepulchersPhase phase, int shadowLayoutIndex = 0)
    {
        _phase = phase;
        _shadowLayoutIndex = shadowLayoutIndex;
    }

    public FourSepulchersEntryFailure ValidateEntry(
        int managerNpcId,
        int leaderObjectId,
        IReadOnlyList<FourSepulchersPartyMemberSnapshot> members)
    {
        if (FourSepulchersCatalog.HallIndex(managerNpcId) < 0)
            return FourSepulchersEntryFailure.WrongNpc;
        var hall = _halls[managerNpcId];
        if (hall.Occupied)
            return FourSepulchersEntryFailure.HallFull;
        if (_phase != FourSepulchersPhase.Entry)
            return FourSepulchersEntryFailure.NotEntryPhase;
        if (members.Count == 0)
            return FourSepulchersEntryFailure.NotInParty;
        if (members[0].ObjectId != leaderObjectId)
            return FourSepulchersEntryFailure.NotPartyLeader;
        if (members.Count < _settings.MinPartyMembers)
            return FourSepulchersEntryFailure.PartyTooSmall;
        foreach (var m in members)
        {
            if (m.EntrancePassCount < 1)
                return FourSepulchersEntryFailure.MemberMissingPass;
            if (m.Dead || !m.InRange)
                return FourSepulchersEntryFailure.MemberOutOfRange;
        }

        return FourSepulchersEntryFailure.None;
    }

    public IReadOnlyList<FourSepulchersEffect> CommitEntry(int managerNpcId, IReadOnlyList<int> memberObjectIds)
    {
        int hallIndex = FourSepulchersCatalog.HallIndex(managerNpcId);
        if (hallIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(managerNpcId));
        var hall = _halls[managerNpcId];
        hall.Occupied = true;
        hall.Cleared = false;
        hall.CurrentRoom = 0;
        hall.ShadowLayoutIndex = _shadowLayoutIndex;
        hall.MemberObjectIds.Clear();
        foreach (int id in memberObjectIds)
            hall.MemberObjectIds.Add(id);

        var (x, y, z) = FourSepulchersCatalog.HallRoom1Spawn(hallIndex);
        var effects = new List<FourSepulchersEffect>();
        foreach (int objectId in memberObjectIds)
        {
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.ConsumePass, objectId));
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.RemoveChapelKeys, objectId));
            int jx = _jitter.Next(-FourSepulchersSettings.EntryTeleportJitter, FourSepulchersSettings.EntryTeleportJitter + 1);
            int jy = _jitter.Next(-FourSepulchersSettings.EntryTeleportJitter, FourSepulchersSettings.EntryTeleportJitter + 1);
            effects.Add(new FourSepulchersEffect(
                FourSepulchersEffectKind.TeleportMember,
                Teleport: new FourSepulchersTeleport(objectId, x + jx, y + jy, z)));
        }

        return effects;
    }

    public void RegisterWaveMob(int managerNpcId, int mobObjectId)
    {
        if (!_halls.TryGetValue(managerNpcId, out var hall))
            return;
        hall.WaveMobObjectIds.Add(mobObjectId);
    }

    public void NoteKeyBoxObject(int managerNpcId, int keyBoxObjectId)
    {
        if (_halls.TryGetValue(managerNpcId, out var hall))
            hall.KeyBoxObjectId = keyBoxObjectId;
    }

    public void NoteHalishaObject(int managerNpcId, int halishaObjectId)
    {
        if (_halls.TryGetValue(managerNpcId, out var hall))
            hall.HalishaObjectId = halishaObjectId;
    }

    public void NoteWigothObject(int managerNpcId, int wigothObjectId)
    {
        if (_halls.TryGetValue(managerNpcId, out var hall))
            hall.WigothObjectId = wigothObjectId;
    }

    public IReadOnlyList<FourSepulchersEffect> OnWaveMobKilled(int managerNpcId, int mobObjectId)
    {
        if (!_halls.TryGetValue(managerNpcId, out var hall))
            return [];
        if (!hall.WaveMobObjectIds.Remove(mobObjectId))
            return [];
        if (hall.WaveMobObjectIds.Count > 0 || hall.KeyBoxActive)
            return [];
        hall.KeyBoxActive = true;
        return [new FourSepulchersEffect(FourSepulchersEffectKind.SpawnKeyBox, managerNpcId, hall.CurrentRoom)];
    }

    public IReadOnlyList<FourSepulchersEffect> OnKeyBoxGranted(int managerNpcId, int keyBoxObjectId, int playerObjectId)
    {
        if (!_halls.TryGetValue(managerNpcId, out var hall) || !hall.KeyBoxActive)
            return [];
        hall.KeyBoxActive = false;
        hall.KeyBoxObjectId = 0;
        return
        [
            new FourSepulchersEffect(FourSepulchersEffectKind.DespawnNpc, keyBoxObjectId),
            new FourSepulchersEffect(FourSepulchersEffectKind.GiveChapelKey, playerObjectId)
        ];
    }

    public FourSepulchersEntryFailure ValidateOpenGate(
        int gatekeeperNpcId,
        IReadOnlyList<FourSepulchersPartyMemberSnapshot> partyMembers)
    {
        if (!FourSepulchersCatalog.TryDoorForGatekeeper(gatekeeperNpcId, out _))
            return FourSepulchersEntryFailure.WrongNpc;
        if (_phase != FourSepulchersPhase.Attack)
            return FourSepulchersEntryFailure.NotEntryPhase;
        int hallIndex = FourSepulchersCatalog.HallIndexForGatekeeper(gatekeeperNpcId);
        if (hallIndex < 0)
            return FourSepulchersEntryFailure.WrongNpc;
        int managerNpcId = FourSepulchersCatalog.ManagerNpcIds[hallIndex];
        var hall = _halls[managerNpcId];
        if (!hall.Occupied)
            return FourSepulchersEntryFailure.HallFull;
        int room = FourSepulchersCatalog.RoomIndexForGatekeeper(gatekeeperNpcId);
        if (room != hall.CurrentRoom)
            return FourSepulchersEntryFailure.WrongNpc;
        return partyMembers.Any(m => m.ChapelKeyCount > 0)
            ? FourSepulchersEntryFailure.None
            : FourSepulchersEntryFailure.MemberMissingChapelKey;
    }

    public IReadOnlyList<FourSepulchersEffect> CommitOpenGate(
        int gatekeeperNpcId,
        IReadOnlyList<int> memberObjectIdsWithKeys)
    {
        if (!FourSepulchersCatalog.TryDoorForGatekeeper(gatekeeperNpcId, out int doorId))
            return [];
        int hallIndex = FourSepulchersCatalog.HallIndexForGatekeeper(gatekeeperNpcId);
        int managerNpcId = FourSepulchersCatalog.ManagerNpcIds[hallIndex];
        var hall = _halls[managerNpcId];
        var effects = new List<FourSepulchersEffect>
        {
            new(FourSepulchersEffectKind.OpenDoor, doorId),
            new(FourSepulchersEffectKind.ScheduleDoorClose, doorId, FourSepulchersSettings.GateAutoCloseMs)
        };
        foreach (int objectId in memberObjectIdsWithKeys)
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.RemoveChapelKeys, objectId));

        hall.CurrentRoom++;
        if (FourSepulchersCatalog.IsFinalGatekeeper(gatekeeperNpcId) && !hall.HalishaSpawned)
        {
            hall.HalishaSpawned = true;
            int npcId = FourSepulchersCatalog.HalishaNpcId(hall.ShadowLayoutIndex, hallIndex);
            var (hx, hy, hz, heading) = FourSepulchersCatalog.HalishaSpawn(hall.ShadowLayoutIndex, hallIndex);
            effects.Add(new FourSepulchersEffect(
                FourSepulchersEffectKind.SpawnHalisha,
                managerNpcId,
                npcId,
                hx,
                heading,
                new FourSepulchersTeleport(0, hy, hz, 0)));
        }

        return effects;
    }

    public bool IsHalishaTemplate(int npcId)
    {
        for (int layout = 0; layout < 4; layout++)
        {
            for (int hall = 0; hall < 4; hall++)
            {
                if (FourSepulchersCatalog.HalishaNpcId(layout, hall) == npcId)
                    return true;
            }
        }

        return false;
    }

    public IReadOnlyList<FourSepulchersEffect> OnHalishaKilled(int managerNpcId, int halishaObjectId, int x, int y, int z)
    {
        if (!_halls.TryGetValue(managerNpcId, out var hall))
            return [];
        hall.Cleared = true;
        hall.HalishaSpawned = false;
        hall.HalishaObjectId = 0;
        var effects = new List<FourSepulchersEffect>
        {
            new(FourSepulchersEffectKind.DespawnNpc, halishaObjectId)
        };
        if (!hall.WigothSpawned)
        {
            hall.WigothSpawned = true;
            effects.Add(new FourSepulchersEffect(
                FourSepulchersEffectKind.SpawnWigoth,
                managerNpcId,
                Teleport: new FourSepulchersTeleport(0, x, y, z)));
        }

        return effects;
    }

    public int? ManagerForHallMember(int playerObjectId)
    {
        foreach (var (managerId, hall) in _halls)
        {
            if (hall.MemberObjectIds.Contains(playerObjectId))
                return managerId;
        }

        return null;
    }

    public int? ManagerForMemberOrHall(int managerNpcId, int playerObjectId) =>
        _halls.TryGetValue(managerNpcId, out var hall) && hall.MemberObjectIds.Contains(playerObjectId)
            ? managerNpcId
            : ManagerForHallMember(playerObjectId);

    List<FourSepulchersEffect> BuildCooldownEffects()
    {
        var effects = new List<FourSepulchersEffect>();
        foreach (var (managerId, hall) in _halls)
        {
            if (!hall.Occupied && hall.MemberObjectIds.Count == 0)
                continue;
            foreach (int objectId in hall.MemberObjectIds)
            {
                effects.Add(new FourSepulchersEffect(
                    FourSepulchersEffectKind.TeleportMember,
                    Teleport: new FourSepulchersTeleport(
                        objectId,
                        FourSepulchersCatalog.ImperialTombExitX,
                        FourSepulchersCatalog.ImperialTombExitY,
                        FourSepulchersCatalog.ImperialTombExitZ)));
            }

            ResetHall(managerId, effects);
        }

        return effects;
    }

    void ResetAllHalls(List<FourSepulchersEffect> effects)
    {
        foreach (int managerId in FourSepulchersCatalog.ManagerNpcIds)
            ResetHall(managerId, effects);
    }

    void ResetHall(int managerNpcId, List<FourSepulchersEffect> effects)
    {
        var hall = _halls[managerNpcId];
        if (hall.KeyBoxObjectId > 0)
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.DespawnNpc, hall.KeyBoxObjectId));
        if (hall.HalishaObjectId > 0)
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.DespawnNpc, hall.HalishaObjectId));
        if (hall.WigothObjectId > 0)
            effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.DespawnNpc, hall.WigothObjectId));
        hall.Occupied = false;
        hall.Cleared = false;
        hall.CurrentRoom = 0;
        hall.KeyBoxActive = false;
        hall.KeyBoxObjectId = 0;
        hall.HalishaSpawned = false;
        hall.HalishaObjectId = 0;
        hall.WigothSpawned = false;
        hall.WigothObjectId = 0;
        hall.MemberObjectIds.Clear();
        hall.WaveMobObjectIds.Clear();
        effects.Add(new FourSepulchersEffect(FourSepulchersEffectKind.ResetHall, managerNpcId));
    }
}