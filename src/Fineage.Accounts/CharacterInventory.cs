using Fineage.Game;

namespace Fineage.Accounts;

public static class CharacterInventory
{
    public static StoredItem[] Rows(PlayerInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var rows = new StoredItem[inventory.Items.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            var item = inventory.Items[i];
            rows[i] = new StoredItem(
                item.ItemId,
                item.Count,
                item.EquippedSlot is { } slot ? (int)slot : -1,
                item.EnchantLevel,
                item.ObjectId,
                item.CustomType1,
                item.CustomType2,
                item.Option1,
                item.Option2);
        }

        return rows;
    }

    public static void Replace(PlayerInventory inventory, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(items);
        Validate(items);
        var rows = new PlayerInventory.StoredRow[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            rows[i] = new PlayerInventory.StoredRow(
                item.ObjectId,
                item.ItemId,
                item.Count,
                item.EnchantLevel,
                item.EquippedSlot,
                item.CustomType1,
                item.CustomType2,
                item.Option1,
                item.Option2);
        }

        inventory.ReplaceFromStored(rows);
    }

    public static PlayerInventory Restore(ItemCatalog catalog, ItemObjectIdAllocator ids, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(items);
        Validate(items);
        var inventory = new PlayerInventory(catalog, ids);
        inventory.SuppressChanges();
        try
        {
            foreach (var row in items)
            {
                if (!catalog.TryGet(row.ItemId, out _))
                    throw new InvalidOperationException(
                        $"Item {row.ItemId} object {row.ObjectId} has no template.");
                ItemInstance instance = row.ObjectId > 0
                    ? inventory.AddRestored(row.ObjectId, row.ItemId, row.Count, row.EnchantLevel, row.CustomType1, row.CustomType2, row.Option1, row.Option2)
                    : inventory.Add(row.ItemId, row.Count, row.EnchantLevel);
                if (row.ObjectId <= 0 && (row.Option1 != 0 || row.Option2 != 0))
                    inventory.SetAugmentation(instance, row.Option1, row.Option2);
                if (row.EquippedSlot >= 0 && instance.Template.Equippable)
                    inventory.Equip(instance);
            }
        }
        finally
        {
            inventory.ResumeChanges();
            inventory.DiscardChanges();
        }

        return inventory;
    }

    public static void Validate(IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var seen = new HashSet<int>();
        foreach (var item in items)
        {
            if (item.ItemId <= 0)
                throw new ArgumentOutOfRangeException(nameof(items), $"Item id {item.ItemId} must be positive.");
            if (item.Count < 1)
                throw new ArgumentOutOfRangeException(nameof(items), $"Item {item.ItemId} count must be at least 1.");
            if (item.EquippedSlot < -1 || item.EquippedSlot > (int)PaperdollSlot.Hair2)
                throw new ArgumentOutOfRangeException(nameof(items), $"Item {item.ItemId} equipped slot {item.EquippedSlot} is outside -1..16.");
            if (item.EnchantLevel < 0 || item.EnchantLevel > EnchantRules.AbsoluteMax)
                throw new ArgumentOutOfRangeException(nameof(items), $"Item {item.ItemId} enchant {item.EnchantLevel} is outside 0..65535.");
            if (item.ObjectId < 0)
                throw new ArgumentOutOfRangeException(nameof(items), $"Item {item.ItemId} object id must not be negative.");
            if (item.ObjectId > 0 && !seen.Add(item.ObjectId))
                throw new ArgumentOutOfRangeException(nameof(items), $"Duplicate item object id {item.ObjectId}.");
        }
    }
}
