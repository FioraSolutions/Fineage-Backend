using Fineage.Accounts;
using Fineage.Game;

namespace Fineage.Zone.World;

/// <summary>Pet vitals vs economy bag persistence split (#1574).</summary>
public sealed partial class ZoneWorld
{
    static StoredItem[] PetBagRows(PetState pet) =>
        pet.Inventory.Items.Select(static i => new StoredItem(i.ItemId, i.Count,
            i.EquippedSlot is { } slot ? (int)slot : -1, i.EnchantLevel, i.ObjectId)).ToArray();

    StoredPet BuildStoredPetRow(ZoneEntity owner, ZoneEntity summon, PetState pet) =>
        new(
            pet.ControlObjectId,
            owner.ObjectId,
            summon.NpcId,
            pet.Name,
            summon.Level,
            pet.Exp,
            Math.Max(0, summon.CurHp),
            Math.Max(0, summon.CurMp),
            pet.Fed,
            PetBagRows(pet));

    /// <summary>Level, HP, fed, name, … — never the bag; row must already exist in SQL (#1574).</summary>
    void SavePetVitals(ZoneEntity owner, ZoneEntity summon)
    {
        if (PetOf(summon) is not { } pet)
            return;
        var row = BuildStoredPetRow(owner, summon, pet) with { Items = [] };
        if (_persist.Enabled)
            _persist.SavePet(row);
        else
        {
            var prior = _petMemory.GetValueOrDefault(row.ControlObjectId);
            _petMemory[row.ControlObjectId] = row with { Items = prior?.Items ?? [] };
        }
    }

    EconomyPetBagWrite NewPetBagWrite(ZoneSession? session, ZoneEntity owner, int controlObjectId)
    {
        if (!TryAccountForOfflineEconomy(owner.ObjectId, session ?? owner.Session, out string account))
            throw new InvalidOperationException(
                $"pet economy write missing account for owner={owner.ObjectId} control={controlObjectId}");
        return new EconomyPetBagWrite(account, owner.ObjectId, controlObjectId)
        {
            SessionFence = session?.SessionFence ?? owner.Session?.SessionFence ?? default,
        };
    }

    void TouchPetMemory(StoredPet row)
    {
        if (_persist.Enabled)
            return;
        if (_petMemory.TryGetValue(row.ControlObjectId, out var current))
            row = MergeCommittedPetMemory(current, row);
        _petMemory[row.ControlObjectId] = row;
    }

    /// <summary>Older economy batches may publish after newer vitals touched memory (#1574).</summary>
    static StoredPet MergeCommittedPetMemory(StoredPet current, StoredPet committed)
    {
        bool currentAhead = current.Level > committed.Level
                            || (current.Level == committed.Level && current.Exp > committed.Exp);
        if (!currentAhead)
            return committed;
        return committed with
        {
            NpcId = current.NpcId,
            Name = current.Name,
            Level = current.Level,
            Exp = current.Exp,
            CurHp = current.CurHp,
            CurMp = current.CurMp,
            Fed = current.Fed,
        };
    }

    /// <summary>Shared enqueue + optional owner inventory dirty + flush when persistence is not deferred.</summary>
    void EnqueuePetEconomy(
        ZoneSession? session,
        ZoneEntity owner,
        EconomyPetBagWrite write,
        bool touchOwnerInventory = false,
        PlayerInventory? inventory = null)
    {
        bool commitNow;
        using (_economyLock.Enter())
        {
            _dirtyPetBags[write.ControlObjectId] = write;
            if (touchOwnerInventory && session is { ObjectId: > 0 } && inventory != null)
                _dirtyInventories[session.ObjectId] = (session, inventory);
            if (session is { ObjectId: > 0 } && InSimulationStep)
                _economyTouched.Add(session.ObjectId);
            commitNow = !InventoryPersistDeferred;
        }

        if (!commitNow)
            return;
        TryCommitDirtyEconomy(discardWithoutPublish: null);
        if (!InSimulationStep)
            AwaitEconomyPersistOffStep();
    }

    void QueuePetUpsert(
        ZoneSession? session,
        ZoneEntity owner,
        StoredPet row,
        bool touchOwnerInventory = false,
        PlayerInventory? inventory = null,
        bool replaceFullPetRow = false)
    {
        var write = NewPetBagWrite(session, owner, row.ControlObjectId);
        write.UpsertRow = row;
        write.Items = row.Items;
        write.ReplaceFullPetRow = replaceFullPetRow;
        TouchPetMemory(row);
        EnqueuePetEconomy(session, owner, write, touchOwnerInventory, inventory);
    }

    void QueuePetBagDelete(ZoneSession? session, ZoneEntity owner, int controlObjectId, bool touchOwnerInventory = false,
        PlayerInventory? inventory = null)
    {
        var write = NewPetBagWrite(session, owner, controlObjectId);
        write.DeletePetRow = true;
        EnqueuePetEconomy(session, owner, write, touchOwnerInventory, inventory);
    }

    /// <summary>Marks the pet bag dirty and flushes when not inside deferred inventory persist.</summary>
    void CommitPetBag(ZoneSession session, ZoneEntity owner, ZoneEntity summon)
    {
        if (PetOf(summon) is not { } pet)
            return;
        QueuePetUpsert(session, owner, BuildStoredPetRow(owner, summon, pet));
    }

    /// <summary>Owner inventory and pet bag snapshots taken together (#1574).</summary>
    void CommitOwnerInventoryAndPetBag(ZoneSession session, ZoneEntity owner, ZoneEntity summon)
    {
        if (owner.Inventory == null || PetOf(summon) is not { } pet)
            return;
        RefreshWeightPenaltyAfterInventoryChange(session);
        QueuePetUpsert(session, owner, BuildStoredPetRow(owner, summon, pet),
            touchOwnerInventory: true, inventory: owner.Inventory);
    }

    /// <summary>Vitals to the snapshot worker; bag through the economy batch.</summary>
    void StorePet(ZoneEntity owner, ZoneEntity summon, bool commitBag)
    {
        SavePetVitals(owner, summon);
        if (commitBag && owner.Session is { } session)
            CommitPetBag(session, owner, summon);
    }

    StoredPet? LoadPet(int controlObjectId)
    {
        if (!_persist.Enabled)
            return LoadPetMemory(controlObjectId);

        using (_economyLock.Enter())
        {
            if (IsPetDeletePendingLocked(controlObjectId))
                return null;
            if (TryResolvePendingPetRowLocked(controlObjectId, out var pending))
                return pending;
        }

        return _persist.FindPet(controlObjectId);
    }

    StoredPet? LoadPetMemory(int controlObjectId)
    {
        using (_economyLock.Enter())
        {
            if (IsPetDeletePendingLocked(controlObjectId))
                return null;
            if (TryResolvePendingPetRowLocked(controlObjectId, out var pending))
                return pending;
        }

        return _petMemory.GetValueOrDefault(controlObjectId);
    }

    bool IsPetDeletePendingLocked(int controlObjectId) =>
        _petDeletesInFlight.ContainsKey(controlObjectId)
        || (_dirtyPetBags.TryGetValue(controlObjectId, out var dirty) && dirty.DeletePetRow);

    bool TryResolvePendingPetRowLocked(int controlObjectId, out StoredPet? row)
    {
        if (_dirtyPetBags.TryGetValue(controlObjectId, out var dirty) && !dirty.DeletePetRow)
        {
            if (dirty.UpsertRow is { } upsert)
            {
                row = upsert;
                return true;
            }

            if (dirty.Items != null)
            {
                row = MergePendingPetItemsLocked(controlObjectId, dirty.Items);
                return row != null;
            }
        }

        if (_petRowsInFlight.TryGetValue(controlObjectId, out var inFlightRow))
        {
            row = inFlightRow;
            return true;
        }

        if (_petBagSnapshotsInFlight.TryGetValue(controlObjectId, out var inFlightItems))
        {
            row = MergePendingPetItemsLocked(controlObjectId, inFlightItems);
            return row != null;
        }

        row = null;
        return false;
    }

    StoredPet? MergePendingPetItemsLocked(int controlObjectId, IReadOnlyList<StoredItem> items)
    {
        var stored = _persist.Enabled ? _persist.FindPet(controlObjectId) : _petMemory.GetValueOrDefault(controlObjectId);
        if (stored == null)
            return null;
        return stored with { Items = items };
    }

    /// <summary>Drops cached in-zone pet snapshot only (never pending economy writes).</summary>
    void ClearPetMemoryCache(int controlObjectId) => _petMemory.Remove(controlObjectId);

    /// <summary>After the first economy insert, vitals may have moved on the live pet or in memory — not batch snapshots.</summary>
    void ResyncPetVitalsAfterFirstEconomyInsert(int controlObjectId)
    {
        foreach (var player in _byId.Values)
        {
            if (player.Kind != ZoneEntityKind.Player || player.Inventory?.Find(controlObjectId) is not { })
                continue;
            var summon = PetEntityOf(player);
            if (summon is not { } s || PetOf(s)?.ControlObjectId != controlObjectId)
                continue;
            SavePetVitals(player, s);
            return;
        }

        if (_petMemory.TryGetValue(controlObjectId, out var mem))
            _persist.SavePet(mem with { Items = [] });
    }
}