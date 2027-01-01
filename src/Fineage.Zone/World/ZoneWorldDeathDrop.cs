using Fineage.Game.Economy;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>aCis <c>Player.onDieDropItem</c>: inventory/equip items onto the death tile by karma/NPC rates.</summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Drop selected inventory rows at the corpse. No drops in a PVP arena/siege zone or between clans at mutual war.
    /// Adena, quest items, and <c>death-drop.json</c> non-droppable ids are skipped.
    /// </summary>
    void OnDieDropItem(ZoneEntity player, int killerObjectId)
    {
        if (player.Inventory == null || player.Session == null)
            return;
        if (ZoneRules.Query(player.X, player.Y, player.Z, player.Race).BlocksItemDrop)
        {
            ZoneLog.Info($"[zone] NoItemDrop skipped death drop obj={player.ObjectId}");
            return;
        }

        _byId.TryGetValue(killerObjectId, out var killer);
        bool killerIsNpc = killer is { Kind: ZoneEntityKind.Npc };
        // aCis onDieDropItem: white victims in a one-sided clan war skip drops when killed by a player.
        if (player.Karma <= 0
            && killer is { Kind: ZoneEntityKind.Player }
            && killer.PledgeType != PledgeProtocol.Academy
            && player.PledgeType != PledgeProtocol.Academy)
        {
            int killerClan = ClanIdFor(killer.ObjectId);
            int victimClan = ClanIdFor(player.ObjectId);
            if (killerClan != 0 && victimClan != 0 && Declared(killerClan, victimClan))
                return;
        }

        // aCis: (!isInsideZone(PVP) || pk == null) — no drop when a player kills you inside a PVP zone.
        if (killer is { Kind: ZoneEntityKind.Player } && InPvpArea(player))
            return;
        var rates = _deathDrop.RatesFor(player.Karma, player.PkKills, killerIsNpc, player.Level);
        if (rates is not { } r)
            return;

        int petControlItemId = PetEntityOf(player)?.Summon?.Pet?.ControlItemId ?? 0;
        var candidates = new List<DeathDropRules.DropCandidate>(player.Inventory.Items.Count);
        foreach (var item in player.Inventory.Items)
        {
            if (!DeathDropRules.CanDieDrop(item, _deathDrop.NonDroppableItemIds, petControlItemId))
                continue;
            candidates.Add(new DeathDropRules.DropCandidate(
                item.ObjectId,
                item.ItemId,
                item.Count,
                item.IsEquipped,
                item.Template.Kind == ItemKind.Weapon));
        }

        var toDrop = _deathDrop.SelectDrops(candidates, r, Rng(_deathRandom, player));
        if (toDrop.Count == 0)
            return;

        var watchers = GroundDropWatchers(player);

        var bag = LedgerAccount.Inventory(player.ObjectId);
        var move = BeginLedgerMove(LedgerTxKind.DeathDrop, player.ObjectId, killerObjectId);
        ObserveLedger(move, bag);

        var planned = new List<(ItemInstance Item, int GroundId, IReadOnlyList<int> Pieces)>();
        foreach (int objectId in toDrop)
        {
            var item = player.Inventory.Find(objectId);
            if (item == null)
                continue;
            IReadOnlyList<int> pieces = item.Template.Stackable ? [] : [item.ObjectId];
            int groundId = item.Template.Stackable ? _itemIds.Next() : item.ObjectId;
            PostOntoGroundPlanned(move, bag, groundId, item.ItemId, item.Count, pieces);
            planned.Add((item, groundId, pieces));
        }

        if (!move.HasPostings)
            return;
        if (move.CheckCommit() != LedgerRejection.None)
        {
            ZoneLog.Warn($"death drop refused for object {player.ObjectId}: ledger rejected the postings");
            return;
        }

        bool gearChanged = false;
        bool droppedWeapon = false;
        var spawned = new List<(ItemInstance Item, ZoneEntity Ground)>();
        foreach (var (item, groundId, _) in planned)
        {
            if (item.IsEquipped)
            {
                gearChanged = true;
                if (item.Template.Kind == ItemKind.Weapon)
                    droppedWeapon = true;
                player.Inventory.Unequip(item);
            }

            int itemId = item.ItemId;
            int count = item.Count;
            var ground = SpawnGroundStack(
                itemId,
                count,
                player.X,
                player.Y,
                player.Z,
                player.InstanceId,
                watchers,
                dropperObjectId: player.ObjectId,
                piece: item.Template.Stackable ? null : item,
                reserveObjectId: item.Template.Stackable ? groundId : null);
            if (ground == null)
            {
                foreach (var (_, failedGround) in spawned)
                    RemoveGroundItem(failedGround);
                ZoneLog.Warn(
                    $"die-drop aborted: ground spawn failed char={player.ObjectId} item={itemId} objectId={item.ObjectId} count={count}");
                return;
            }

            spawned.Add((item, ground));
            ZoneLog.Info($"die-drop object={player.ObjectId} item={itemId} count={count} karma={player.Karma} pk={player.PkKills}");
        }

        foreach (var (item, _) in spawned)
            player.Inventory.Remove(item);

        move.Commit(LedgerHoldingsOf);
        if (droppedWeapon)
        {
            player.SoulshotCharged = false;
            player.SpiritshotCharge = 0;
        }

        if (spawned.Count > 0)
            SaveInventory(player.Session, player.Inventory);

        if (gearChanged)
        {
            RefreshGradePenalty(player);
            RefreshPlayerMaxima(player, fanout: true);
            RefreshRunSpeedAndFanout(player);
            BroadcastUserInfo(player);
        }
    }

    /// <summary>Count of live ground stacks (death loot / bag drops).</summary>
    internal int GroundItemCount()
    {
        using (_affinity.Step())
            return _byId.Values.Count(e => e.Kind == ZoneEntityKind.GroundItem);
    }

    /// <summary>ObjectId of the first live ground stack (test helper).</summary>
    internal int FindGroundObjectId()
    {
        using (_affinity.Step())
        {
            foreach (var e in _byId.Values)
            {
                if (e.Kind == ZoneEntityKind.GroundItem)
                    return e.ObjectId;
            }
        }
        return 0;
    }

    /// <summary>Object ids of every live ground stack (test helper).</summary>
    internal IReadOnlyList<int> GroundObjectIds()
    {
        using (_affinity.Step())
            return _byId.Values.Where(e => e.Kind == ZoneEntityKind.GroundItem).Select(e => e.ObjectId).ToList();
    }
}