using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Protocol;
using Fineage.Zone.FourSepulchers;
using Fineage.Zone.NpcHtml;

namespace Fineage.Zone.World;

/// <summary>aCis Interlude C6 <c>FourSepulchersManager</c> entry, doors, keys, Halisha (#1734 PR10).</summary>
public sealed partial class ZoneWorld
{
    FourSepulchersManager _fourSepulchers = new();

    internal FourSepulchersManager FourSepulchers => _fourSepulchers;

    void InitFourSepulchers(FourSepulchersManager? manager = null)
    {
        _fourSepulchers = manager ?? new FourSepulchersManager();
        ApplyFourSepulchersEffects(_fourSepulchers.SyncPhase(WallNow()));
    }

    void TickFourSepulchers(long wallUnixMs) =>
        ApplyFourSepulchersEffects(_fourSepulchers.SyncPhase(DateTimeOffset.FromUnixTimeMilliseconds(wallUnixMs)));

    /// <summary>Test hook: advance the hourly phase at the kit wall clock.</summary>
    internal void AdvanceFourSepulchersPhase(DateTimeOffset wallUtc) =>
        RunOnWorldThread(() => ApplyFourSepulchersEffects(_fourSepulchers.SyncPhase(wallUtc)));

    string? FourSepulchersManagerTalk(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        if (!FourSepulchersCatalog.IsManagerNpc(npc.NpcId))
            return null;
        var members = BuildFourSepulchersPartySnapshots(player, FourSepulchersSettings.PartyEntryRadius);
        var failure = _fourSepulchers.ValidateEntry(npc.NpcId, player.ObjectId, members);
        string suffix = failure switch
        {
            FourSepulchersEntryFailure.None => "OK",
            FourSepulchersEntryFailure.HallFull => "FULL",
            FourSepulchersEntryFailure.NotEntryPhase => "NE",
            FourSepulchersEntryFailure.PartyTooSmall => "SP",
            FourSepulchersEntryFailure.NotPartyLeader => "NL",
            FourSepulchersEntryFailure.MemberMissingPass => "SE",
            FourSepulchersEntryFailure.MemberOutOfRange => "SE",
            FourSepulchersEntryFailure.NotInParty => "SP",
            _ => "NE"
        };
        if (failure == FourSepulchersEntryFailure.None)
        {
            var ids = members.Select(m => m.ObjectId).ToList();
            ApplyFourSepulchersEffects(_fourSepulchers.CommitEntry(npc.NpcId, ids));
        }

        return SendNpcScriptFolderPage(session, player, npc, NpcHtmlPaths.Folder(npc.NpcType, npc.NpcId),
            $"{npc.NpcId}-{suffix}.htm");
    }

    string? ApplyFourSepulchersOpenGate(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        if (!FourSepulchersCatalog.TryDoorForGatekeeper(npc.NpcId, out _))
            return "bad_request";
        var snapshots = BuildFourSepulchersPartySnapshots(player, int.MaxValue);
        var failure = _fourSepulchers.ValidateOpenGate(npc.NpcId, snapshots);
        if (failure == FourSepulchersEntryFailure.MemberMissingChapelKey)
            return SendNpcScriptFolderPage(session, player, npc, "SepulcherNpc", "Gatekeeper-no.htm");
        if (failure != FourSepulchersEntryFailure.None)
            return "bad_request";
        var withKeys = snapshots.Where(m => m.ChapelKeyCount > 0).Select(m => m.ObjectId).ToList();
        ApplyFourSepulchersEffects(_fourSepulchers.CommitOpenGate(npc.NpcId, withKeys));
        return null;
    }

    string? FourSepulchersKeyBoxTalk(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        if (!FourSepulchersCatalog.IsKeyBoxNpc(npc.NpcId))
            return null;
        int? managerId = _fourSepulchers.ManagerForHallMember(player.ObjectId);
        if (managerId is not int mgr)
            return null;
        ApplyFourSepulchersEffects(_fourSepulchers.OnKeyBoxGranted(mgr, npc.ObjectId, player.ObjectId));
        return null;
    }

    void TryFourSepulchersOnNpcDeath(ZoneEntity npc, ZoneEntity? killer)
    {
        if (_fourSepulchers.IsHalishaTemplate(npc.NpcId))
        {
            int? mgr = null;
            foreach (int managerId in FourSepulchersCatalog.ManagerNpcIds)
            {
                if (_fourSepulchers.Hall(managerId).HalishaObjectId == npc.ObjectId)
                {
                    mgr = managerId;
                    break;
                }
            }

            if (mgr is int halishaHallManager)
                ApplyFourSepulchersEffects(_fourSepulchers.OnHalishaKilled(halishaHallManager, npc.ObjectId, npc.X, npc.Y, npc.Z));
            return;
        }

        foreach (int managerId in FourSepulchersCatalog.ManagerNpcIds)
            ApplyFourSepulchersEffects(_fourSepulchers.OnWaveMobKilled(managerId, npc.ObjectId));
    }

    List<FourSepulchersPartyMemberSnapshot> BuildFourSepulchersPartySnapshots(ZoneEntity leader, int range)
    {
        var list = new List<FourSepulchersPartyMemberSnapshot>();
        if (_party.Of(leader.ObjectId) is { } party)
        {
            foreach (int memberId in party.MemberIds)
            {
                if (!_byId.TryGetValue(memberId, out var member) || member.Session == null)
                    continue;
                list.Add(SnapshotFourSepulchersMember(member, leader, range));
            }

            return list;
        }

        list.Add(SnapshotFourSepulchersMember(leader, leader, range));
        return list;
    }

    FourSepulchersPartyMemberSnapshot SnapshotFourSepulchersMember(ZoneEntity member, ZoneEntity leader, int range)
    {
        var inv = member.Inventory;
        int pass = inv?.CountOf(FourSepulchersCatalog.EntrancePassItemId) ?? 0;
        int key = inv?.CountOf(FourSepulchersCatalog.ChapelKeyItemId) ?? 0;
        bool inRange = range == int.MaxValue || Distance3D(member, leader) <= range;
        return new FourSepulchersPartyMemberSnapshot(member.ObjectId, member.Dead, inRange, pass, key);
    }

    void ApplyFourSepulchersEffects(IReadOnlyList<FourSepulchersEffect> effects)
    {
        if (effects.Count == 0)
            return;
        using (_affinity.Step())
        {
            foreach (var effect in effects)
            {
                switch (effect.Kind)
                {
                    case FourSepulchersEffectKind.CloseAllDoors:
                        foreach (int doorId in FourSepulchersCatalog.AllHallDoorIds())
                            TrySetDoorOpen(doorId, open: false);
                        break;
                    case FourSepulchersEffectKind.OpenDoor:
                        TrySetDoorOpen(effect.Int0, open: true);
                        break;
                    case FourSepulchersEffectKind.ScheduleDoorClose:
                        _doorAutoCloseAtMs[effect.Int0] = WallNow().ToUnixTimeMilliseconds() + effect.Int1;
                        break;
                    case FourSepulchersEffectKind.TeleportMember:
                        if (_byId.TryGetValue(effect.Teleport.ObjectId, out var tp) && tp.Session != null)
                            TeleportPlayer(tp.Session, effect.Teleport.X, effect.Teleport.Y, effect.Teleport.Z);
                        break;
                    case FourSepulchersEffectKind.ConsumePass:
                        if (_byId.TryGetValue(effect.Int0, out var passPlayer) && passPlayer.Session != null)
                            NpcScriptConsumeItem(passPlayer.Session, passPlayer, FourSepulchersCatalog.EntrancePassItemId,
                                1, LedgerTxKind.QuestReward);
                        break;
                    case FourSepulchersEffectKind.RemoveChapelKeys:
                        if (_byId.TryGetValue(effect.Int0, out var keyPlayer) && keyPlayer.Session != null)
                        {
                            int count = keyPlayer.Inventory?.CountOf(FourSepulchersCatalog.ChapelKeyItemId) ?? 0;
                            if (count > 0)
                                NpcScriptConsumeItem(keyPlayer.Session, keyPlayer, FourSepulchersCatalog.ChapelKeyItemId,
                                    count, LedgerTxKind.QuestReward);
                        }

                        break;
                    case FourSepulchersEffectKind.GiveChapelKey:
                        if (_byId.TryGetValue(effect.Int0, out var recv) && recv.Session != null)
                            NpcScriptGiveItem(recv.Session, recv, FourSepulchersCatalog.ChapelKeyItemId, 1);
                        break;
                    case FourSepulchersEffectKind.SpawnKeyBox:
                        SpawnFourSepulchersKeyBox(effect.Int0, effect.Int1);
                        break;
                    case FourSepulchersEffectKind.SpawnHalisha:
                        SpawnFourSepulchersHalisha(effect.Int0, effect.Int1, effect.Int2, effect.Teleport.X, effect.Teleport.Y,
                            effect.Int3);
                        break;
                    case FourSepulchersEffectKind.SpawnWigoth:
                        SpawnFourSepulchersWigoth(effect.Int0, effect.Teleport.X, effect.Teleport.Y, effect.Teleport.Z);
                        break;
                    case FourSepulchersEffectKind.DespawnNpc:
                        if (_byId.TryGetValue(effect.Int0, out var deadNpc))
                            DespawnNpc(deadNpc);
                        break;
                    case FourSepulchersEffectKind.ResetHall:
                        break;
                }
            }
        }
    }

    void SpawnFourSepulchersKeyBox(int managerNpcId, int roomIndex)
    {
        int hallIndex = FourSepulchersCatalog.HallIndex(managerNpcId);
        var (bx, by, bz) = FourSepulchersCatalog.HallRoom1Spawn(hallIndex);
        var box = SpawnFolkNpc(FourSepulchersCatalog.KeyBoxNpcIdMin, bx + roomIndex * 40, by, bz);
        _fourSepulchers.NoteKeyBoxObject(managerNpcId, box.ObjectId);
    }

    void SpawnFourSepulchersHalisha(int managerNpcId, int halishaNpcId, int x, int y, int z, int heading)
    {
        var mob = SpawnMonsterAt(halishaNpcId, x, y, z);
        mob.Heading = heading;
        _fourSepulchers.NoteHalishaObject(managerNpcId, mob.ObjectId);
    }

    void SpawnFourSepulchersWigoth(int managerNpcId, int x, int y, int z)
    {
        var wigoth = SpawnFolkNpc(FourSepulchersCatalog.GhostOfWigothNpcId, x, y, z);
        _fourSepulchers.NoteWigothObject(managerNpcId, wigoth.ObjectId);
    }

    internal void RegisterFourSepulchersWaveMob(int managerNpcId, int mobObjectId) =>
        _fourSepulchers.RegisterWaveMob(managerNpcId, mobObjectId);

    internal void ApplyFourSepulchersEffectsForTests(IReadOnlyList<FourSepulchersEffect> effects) =>
        ApplyFourSepulchersEffects(effects);
}