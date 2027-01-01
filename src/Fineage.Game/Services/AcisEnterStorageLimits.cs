namespace Fineage.Game.Services;

/// <summary>
/// aCis <c>ExStorageMaxCount</c> base limits from <c>Config.java</c> defaults and
/// <c>Player.getInventoryLimit</c> / <c>getWareHouseLimit</c> / … without live stat bonuses
/// (<c>Stats.INV_LIM</c>, <c>WH_LIM</c>, …). Stat extras belong in a later parity pass.
/// </summary>
public static class AcisEnterStorageLimits
{
    public const int RaceDwarf = 4;

    // Config.java players.getProperty defaults (aCis_382_LATEST_STABLE).
    public const int InventoryNoDwarf = 80;
    public const int InventoryDwarf = 100;
    public const int WarehouseNoDwarf = 100;
    public const int WarehouseDwarf = 120;
    public const int FreightSlots = 20;
    public const int PvtStoreSlotsOther = 4;
    public const int PvtStoreSlotsDwarf = 5;
    public const int CommonRecipeLimit = 50;
    public const int DwarfRecipeLimit = 50;

    public static int InventoryLimit(int race) =>
        race == RaceDwarf ? InventoryDwarf : InventoryNoDwarf;

    public static int WarehouseLimit(int race) =>
        race == RaceDwarf ? WarehouseDwarf : WarehouseNoDwarf;

    public static int PrivateStoreLimit(int race) =>
        race == RaceDwarf ? PvtStoreSlotsDwarf : PvtStoreSlotsOther;

    public static ExStorageMaxCountLimits ForPlayer(int race) =>
        new(
            InventoryLimit(race),
            WarehouseLimit(race),
            FreightSlots,
            PrivateStoreLimit(race),
            PrivateStoreLimit(race),
            DwarfRecipeLimit,
            CommonRecipeLimit);
}

public readonly record struct ExStorageMaxCountLimits(
    int Inventory,
    int Warehouse,
    int Freight,
    int PrivateSell,
    int PrivateBuy,
    int DwarfRecipe,
    int CommonRecipe);