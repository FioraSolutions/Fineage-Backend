namespace Fineage.QaBots.Sdk;

public static class QaShotInventory
{
    public static int CountItem(QaWorldSnapshot snapshot, int itemId) =>
        snapshot.Inventory.Bag.Concat(snapshot.Inventory.Equipped)
            .Where(e => e.ItemId == itemId)
            .Sum(e => e.Count);
}