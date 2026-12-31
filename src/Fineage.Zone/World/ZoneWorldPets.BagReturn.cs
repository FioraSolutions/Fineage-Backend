using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// aCis <c>PetInventory.deleteMe</c> after corpsey decay: each pet-bag row goes to the owner inventory when a slot
    /// fits (weight is not checked), otherwise to the ground near the owner (±<see cref="DeathDropScatter"/>). The
    /// control collar is destroyed in the same ledger transaction. No-op paths still return true when there is nothing to move.
    /// </summary>
    bool TryReturnPetBagOnDecay(ZoneEntity owner, ZoneSession session, PetState pet)
    {
        if (owner.Inventory == null)
            return false;

        var inventory = owner.Inventory;
        var petAcct = LedgerAccount.Pet(pet.ControlObjectId);
        var ownerAcct = LedgerAccount.Inventory(owner.ObjectId);
        var destroyed = LedgerAccount.Of(SystemAccount.Destroyed);

        var items = pet.Inventory.Items.ToArray();
        ItemInstance? collar = inventory.Find(pet.ControlObjectId);
        if (items.Length == 0 && collar == null)
            return true;

        int slotLimit = WarehouseRules.InventorySlots(owner.Race);
        int freeSlots = slotLimit - inventory.Items.Count;
        var stackableLandingInInv = new HashSet<int>();
        foreach (var stack in inventory.Items)
        {
            if (stack.Template.Stackable)
                stackableLandingInInv.Add(stack.ItemId);
        }

        var toInventory = new List<ItemInstance>();
        var toGround = new List<(ItemInstance Item, int GroundId, int Dx, int Dy, IReadOnlyList<int> Pieces)>();
        var scatterRng = Rng(_combatRandom, owner);

        foreach (var item in items)
        {
            bool merges = item.Template.Stackable
                && (inventory.FindByItemId(item.ItemId) != null || stackableLandingInInv.Contains(item.ItemId));
            int needSlots = merges ? 0 : item.Template.Stackable ? 1 : item.Count;
            if (needSlots <= freeSlots)
            {
                freeSlots -= needSlots;
                if (item.Template.Stackable && inventory.FindByItemId(item.ItemId) == null)
                    stackableLandingInInv.Add(item.ItemId);
                toInventory.Add(item);
                continue;
            }

            int groundId = item.Template.Stackable ? _itemIds.Next() : item.ObjectId;
            IReadOnlyList<int> pieces = item.Template.Stackable ? [] : [item.ObjectId];
            int dx = scatterRng.Next(DeathDropScatter * 2 + 1) - DeathDropScatter;
            int dy = scatterRng.Next(DeathDropScatter * 2 + 1) - DeathDropScatter;
            toGround.Add((item, groundId, dx, dy, pieces));
        }

        var move = BeginLedgerMove(LedgerTxKind.PetBagReturn, owner.ObjectId, pet.ControlObjectId);
        ObserveLedger(move, petAcct);
        ObserveLedger(move, ownerAcct);

        var watchers = GroundDropWatchers(owner);
        var changes = new List<InventoryUpdateEntryMsg>();

        bool ok = CommitLedgerMutation(
            move,
            $"pet bag return owner={owner.ObjectId} control={pet.ControlObjectId}",
            plan: () =>
            {
                foreach (var item in toInventory)
                    PostInventoryRow(move, petAcct, ownerAcct, item, item.Count);
                foreach (var (item, groundId, _, _, pieces) in toGround)
                    PostOntoGroundPlanned(move, petAcct, groundId, item.ItemId, item.Count, pieces);

                if (collar != null)
                {
                    IReadOnlyList<int> collarPieces = collar.Template.Stackable ? [] : [collar.ObjectId];
                    move.Post(ownerAcct, collar.ItemId, -collar.Count, collarPieces);
                    move.Post(destroyed, collar.ItemId, collar.Count);
                }
            },
            apply: () =>
            {
                foreach (var item in toInventory)
                    MovePetItem(pet.Inventory, inventory, item, item.Count, null, changes);

                foreach (var (item, groundId, dx, dy, _) in toGround)
                {
                    int count = item.Count;
                    if (item.IsEquipped)
                        pet.Inventory.Unequip(item);
                    pet.Inventory.Remove(item);
                    if (SpawnGroundStack(
                            item.ItemId,
                            count,
                            owner.X + dx,
                            owner.Y + dy,
                            owner.Z,
                            owner.InstanceId,
                            watchers,
                            dropperObjectId: owner.ObjectId,
                            piece: item.Template.Stackable ? null : item,
                            reserveObjectId: item.Template.Stackable ? groundId : null)
                        == null)
                        throw new InvalidOperationException(
                            $"pet bag ground spawn failed owner={owner.ObjectId} item={item.ItemId} object={item.ObjectId}");
                }

                if (collar != null)
                {
                    inventory.Remove(collar);
                    changes.Add(InventoryMessages.Update(InventoryChange.Remove, collar).Changes[0]);
                    string name = ItemName(session.Language, collar.ItemId);
                    SelfLine(session, SysMsgItemDisappeared, $"{name} has disappeared.", name);
                }

                if (changes.Count > 0)
                    FanInventory(session, Collapse(changes));
            },
            LedgerHoldingsOf);

        if (!ok)
            return false;

        if (toInventory.Count > 0 || collar != null)
            SaveInventory(session, inventory);
        return true;
    }
}