using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Protocol.Security;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Shared guards for destroy/drop/crystallize before any ledger move (#1193).</summary>
    CommandValidationResult ValidateInventoryItemMutation(
        ZoneSession session,
        int objectId,
        int count,
        bool allowWhileFishing,
        bool destroy)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player) || player.Inventory == null)
            return CommandValidationResult.Fail(
                CommandValidationReason.InvalidState,
                "world",
                "player is not in the world");

        if (player.Dead)
            return CommandValidationResult.Fail(
                CommandValidationReason.InvalidState,
                InventoryProtocol.Dead,
                "player is dead");

        if (!allowWhileFishing && player.Fishing)
            return CommandValidationResult.Fail(
                CommandValidationReason.InvalidState,
                FishingProtocol.Busy,
                "player is fishing");

        if (objectId <= 0 || count < 1)
            return CommandValidationResult.Fail(
                CommandValidationReason.Range,
                "bad_request",
                $"invalid objectId={objectId} or count={count}");

        var item = player.Inventory.Find(objectId);
        if (item == null || item.IsEquipped)
            return CommandValidationResult.Fail(
                CommandValidationReason.Ownership,
                InventoryProtocol.NotOwned,
                $"object {objectId} is not in the bag or is equipped");

        if (item.IsAugmented)
            return CommandValidationResult.Fail(
                CommandValidationReason.InvalidState,
                "augmented",
                "augmented item cannot be discarded");

        if (destroy ? !ItemTransferRules.IsDestroyable(item) : !ItemTransferRules.IsDropable(item))
            return CommandValidationResult.Fail(
                CommandValidationReason.InvalidState,
                destroy ? "bad_request" : "bad_request",
                destroy
                    ? $"item template {item.ItemId} cannot be destroyed"
                    : $"item template {item.ItemId} cannot be dropped");

        if (item.Count < count)
            return CommandValidationResult.Fail(
                CommandValidationReason.Range,
                "bad_request",
                $"requested count {count} exceeds stack {item.Count}");

        return CommandValidationResult.Ok;
    }
}