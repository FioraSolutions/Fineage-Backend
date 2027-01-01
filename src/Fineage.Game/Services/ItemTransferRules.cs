namespace Fineage.Game.Services;

/// <summary>
/// aCis Interlude C6 <c>ItemInstance</c> transfer gates (<c>isTradable</c>, <c>isDropable</c>, <c>isDestroyable</c>,
/// <c>isDepositable</c>, <c>isShadowItem</c>, hero gear). One policy for every player-initiated move path.
/// </summary>
public static class ItemTransferRules
{
    /// <summary>aCis <c>isTradable()</c>: augmented items never trade.</summary>
    public static bool IsTradable(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsAugmented || IsHeroItem(item.Template))
            return false;
        return item.Template.Tradeable;
    }

    /// <summary>aCis <c>isDropable()</c>: augmented items never drop to ground or on death.</summary>
    public static bool IsDropable(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsAugmented || IsHeroItem(item.Template))
            return false;
        return item.Template.Dropable;
    }

    /// <summary>aCis <c>isDestroyable()</c>: quest items cannot be destroyed from the inventory.</summary>
    public static bool IsDestroyable(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Template.QuestItem)
            return false;
        return item.Template.Destroyable;
    }

    /// <summary>
    /// aCis <c>isDepositable(isPrivateWareHouse)</c>. Clan warehouse and freight require tradable non-shadow items.
    /// </summary>
    public static bool IsDepositable(ItemInstance item, bool privateWarehouse)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsEquipped || IsHeroItem(item.Template) || !item.Template.Depositable)
            return false;
        if (!privateWarehouse && (!IsTradable(item) || IsShadowItem(item)))
            return false;
        return true;
    }

    /// <summary>aCis <c>isShadowItem()</c>: rental shadow weapons (template flag or instance mana when modeled).</summary>
    public static bool IsShadowItem(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.ShadowMana >= 0 || item.Template.Shadow;
    }

    /// <summary>aCis <c>isHeroItem()</c> on template (equip condition <c>hero: true</c>).</summary>
    public static bool IsHeroItem(ItemTemplate template) => CrystallizeRules.IsHeroOnly(template);

    /// <summary>PK death and ground drop: same filters as aCis <c>onDieDropItem</c> item loop before rolling.</summary>
    public static bool CanDropOnPkDeath(
        ItemInstance item,
        IReadOnlySet<int> nonDroppableItemIds,
        int petControlItemId)
    {
        if (item.ItemId == WarehouseRules.AdenaItemId)
            return false;
        if (!IsDropable(item))
            return false;
        if (IsShadowItem(item))
            return false;
        if (nonDroppableItemIds.Contains(item.ItemId))
            return false;
        if (petControlItemId != 0 && item.ItemId == petControlItemId)
            return false;
        return true;
    }
}