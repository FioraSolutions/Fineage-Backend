using Fineage.Accounts;

namespace Fineage.Login.Cabinet;

/// <summary>Sums Adena (item 57) in the character bag only — never warehouse, freight, or paperdoll.</summary>
public static class CabinetAdena
{
    public const int ItemId = 57;

    public static long SumInventoryAdena(IReadOnlyList<StoredItem>? items)
    {
        if (items == null || items.Count == 0)
            return 0;

        long sum = 0;
        foreach (StoredItem item in items)
        {
            if (item.ItemId != ItemId)
                continue;
            if (item.EquippedSlot >= 0)
                continue;
            sum += item.Count;
        }

        return sum;
    }
}