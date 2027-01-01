namespace Fineage.Game.Shops;

public enum ShopDeny
{
    Quantity,
    NotTradable,
    Pocket,
    Stock,
    Weight,
    Slots,
    Adena,
    Ingredients
}

public enum ShopTouchKind
{
    Add,
    Modify,
    Remove
}

public readonly record struct ShopLine(int ItemId, int Count);

public readonly record struct ShopObjectLine(int ObjectId, int Count);

/// <summary>Limited buylist stock reserved during <see cref="ShopTrade.Buy"/> before the ledger commits.</summary>
public readonly record struct ShopStockTake(int ListId, int ItemId, int Count);

public readonly record struct ShopTouch(ShopTouchKind Kind, ItemInstance Item);

/// <summary>Value that reached or left the player in a trade; <see cref="InstanceIds"/> lists non-stackable pieces.</summary>
public sealed record ShopTransfer(int ItemId, long Count, IReadOnlyList<int> InstanceIds);

public sealed class ShopMutation
{
    public ShopDeny? Deny { get; private init; }
    public int MissingCount { get; private init; }
    public string MissingName { get; private init; } = "";
    public List<ShopTouch> Touches { get; } = [];
    public List<ItemInstance> Taken { get; } = [];

    /// <summary>Limited stock decremented during buy; restored when the ledger refuses the move.</summary>
    public List<ShopStockTake> StockTaken { get; } = [];

    /// <summary>What the player received, adena included, as the rule priced it.</summary>
    public List<ShopTransfer> Gained { get; } = [];

    /// <summary>What the player gave, adena included, as the rule priced it.</summary>
    public List<ShopTransfer> Lost { get; } = [];
    /// <summary>Castle share of a buy (Mobius <c>RequestBuyItem</c> castle tax), credited to the castle treasury.</summary>
    public long CastleTax { get; set; }

    public bool Ok => Deny == null;

    public static ShopMutation Fail(ShopDeny deny, int missingCount = 0, string? missingName = null) => new()
    {
        Deny = deny,
        MissingCount = missingCount,
        MissingName = missingName ?? ""
    };
}

public sealed class PreparedMultiSell
{
    readonly Dictionary<int, PreparedShopEntry> _byId;

    public PreparedMultiSell(int listId, bool maintainEnchantment, bool inventoryOnly, IReadOnlyList<PreparedShopEntry> entries)
    {
        ListId = listId;
        MaintainEnchantment = maintainEnchantment;
        InventoryOnly = inventoryOnly;
        Entries = entries;
        _byId = new Dictionary<int, PreparedShopEntry>();
        foreach (var entry in entries)
            _byId[entry.EntryId] = entry;
    }

    public int ListId { get; }
    public bool MaintainEnchantment { get; }
    public bool InventoryOnly { get; }
    public IReadOnlyList<PreparedShopEntry> Entries { get; }

    public PreparedShopEntry? Find(int entryId) => _byId.GetValueOrDefault(entryId);
}

public sealed record PreparedShopEntry(
    int EntryId,
    int TemplateEntryId,
    bool Stackable,
    int TaxAmount,
    IReadOnlyList<PreparedShopPart> Ingredients,
    IReadOnlyList<PreparedShopPart> Products);

public sealed record PreparedShopPart(int ItemId, int Count, int Enchant);
