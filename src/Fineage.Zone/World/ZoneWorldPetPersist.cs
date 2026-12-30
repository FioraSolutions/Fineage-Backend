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

    /// <summary>Level, HP, fed, name, … — never the bag.</summary>
    void SavePetVitals(ZoneEntity owner, ZoneEntity summon)
    {
        if (PetOf(summon) is not { } pet)
            return;
        var row = BuildStoredPetRow(owner, summon, pet);
        if (_persist.Enabled)
            _persist.SavePet(row);
        else
        {
            var prior = _petMemory.GetValueOrDefault(row.ControlObjectId);
            _petMemory[row.ControlObjectId] = row with { Items = prior?.Items ?? [] };
        }
    }

    EconomyPetBagWrite NewPetBagWrite(ZoneSession? session, ZoneEntity owner, int controlObjectId) =>
        new(session?.Account ?? owner.Session?.Account ?? "", owner.ObjectId, controlObjectId)
        {
            SessionFence = session?.SessionFence ?? owner.Session?.SessionFence ?? default,
        };

    void QueuePetBagEconomy(ZoneSession? session, ZoneEntity owner, PetState pet, IReadOnlyList<StoredItem> items) =>
        QueuePetBagItemsEconomy(session, owner, pet.ControlObjectId, items);

    void QueuePetBagItemsEconomy(ZoneSession? session, ZoneEntity owner, int controlObjectId, IReadOnlyList<StoredItem> items)
    {
        var write = NewPetBagWrite(session, owner, controlObjectId);
        write.Items = items;
        using (_economyLock.Enter())
            _dirtyPetBags[controlObjectId] = write;
        FlushPetEconomyIfReady(session);
    }

    void QueuePetBagDelete(ZoneSession session, ZoneEntity owner, int controlObjectId)
    {
        var write = NewPetBagWrite(session, owner, controlObjectId);
        write.DeletePetRow = true;
        using (_economyLock.Enter())
            _dirtyPetBags[controlObjectId] = write;
        FlushPetEconomyIfReady(session);
    }

    void FlushPetEconomyIfReady(ZoneSession? session)
    {
        bool commitNow;
        using (_economyLock.Enter())
        {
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

    /// <summary>Marks the pet bag dirty and flushes when not inside deferred inventory persist.</summary>
    void CommitPetBag(ZoneSession session, ZoneEntity owner, ZoneEntity summon)
    {
        if (PetOf(summon) is not { } pet)
            return;
        QueuePetBagEconomy(session, owner, pet, PetBagRows(pet));
    }

    /// <summary>Owner inventory and pet bag snapshots taken together (#1574).</summary>
    void CommitOwnerInventoryAndPetBag(ZoneSession session, ZoneEntity owner, ZoneEntity summon)
    {
        if (owner.Inventory == null || PetOf(summon) is not { } pet)
            return;
        RefreshWeightPenaltyAfterInventoryChange(session);
        StoredItem[] petItems = PetBagRows(pet);
        bool commitNow;
        using (_economyLock.Enter())
        {
            _dirtyInventories[session.ObjectId] = (session, owner.Inventory);
            var write = NewPetBagWrite(session, owner, pet.ControlObjectId);
            write.Items = petItems;
            _dirtyPetBags[pet.ControlObjectId] = write;
            if (InSimulationStep)
                _economyTouched.Add(session.ObjectId);
            commitNow = !InventoryPersistDeferred;
        }

        if (!commitNow)
            return;
        TryCommitDirtyEconomy(discardWithoutPublish: null);
        if (!InSimulationStep)
            AwaitEconomyPersistOffStep();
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
            return _petMemory.GetValueOrDefault(controlObjectId);

        IReadOnlyList<StoredItem>? pendingItems = null;
        using (_economyLock.Enter())
        {
            if (_dirtyPetBags.TryGetValue(controlObjectId, out var dirty) && dirty.Items != null)
                pendingItems = dirty.Items;
            else if (_petBagSnapshotsInFlight.TryGetValue(controlObjectId, out var inFlight))
                pendingItems = inFlight;
        }

        var stored = _persist.FindPet(controlObjectId);
        if (pendingItems == null)
            return stored;
        if (stored == null)
        {
            return new StoredPet(controlObjectId, 0, 0, "", 1, 0, 0, 0, 0, pendingItems);
        }

        return stored with { Items = pendingItems };
    }

    /// <summary>Drops cached pet rows after the economy batch deleted the SQL row.</summary>
    void ForgetPet(int controlObjectId)
    {
        _petMemory.Remove(controlObjectId);
        using (_economyLock.Enter())
        {
            _dirtyPetBags.Remove(controlObjectId);
            _petBagSnapshotsInFlight.Remove(controlObjectId);
        }
    }
}