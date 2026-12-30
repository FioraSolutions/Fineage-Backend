using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public static class InventoryPersistence
{
    public static bool Match(QaWorldSnapshot before, QaWorldSnapshot after, out string? detail)
    {
        detail = null;
        if (before.Level != after.Level)
        {
            detail = $"level {before.Level} -> {after.Level}";
            return false;
        }

        if (before.Inventory.Adena != after.Inventory.Adena)
        {
            detail = $"adena {before.Inventory.Adena} -> {after.Inventory.Adena}";
            return false;
        }

        string bagBefore = BagSignature(before);
        string bagAfter = BagSignature(after);
        if (bagBefore != bagAfter)
        {
            detail = $"bag changed: {bagBefore} -> {bagAfter}";
            return false;
        }

        string eqBefore = EquipSignature(before);
        string eqAfter = EquipSignature(after);
        if (eqBefore != eqAfter)
        {
            detail = $"equipped changed: {eqBefore} -> {eqAfter}";
            return false;
        }

        return true;
    }

    static string BagSignature(QaWorldSnapshot s) =>
        string.Join(",", s.Inventory.Bag.OrderBy(b => b.ItemId).Select(b => $"{b.ItemId}x{b.Count}"));

    static string EquipSignature(QaWorldSnapshot s) =>
        string.Join(",", s.Inventory.Equipped.OrderBy(b => b.EquippedSlot).Select(b => $"{b.EquippedSlot}:{b.ItemId}"));
}