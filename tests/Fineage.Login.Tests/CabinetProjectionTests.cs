using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login.Cabinet;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class CabinetProjectionTests
{
    [Fact]
    public void Adena_sums_item_57_in_bag_only()
    {
        var items = new[]
        {
            new StoredItem(57, 100, -1),
            new StoredItem(57, 50, (int)PaperdollSlot.RHand),
            new StoredItem(365, 1, -1),
        };
        Assert.Equal(100, CabinetAdena.SumInventoryAdena(items));
    }

    [Fact]
    public void Inventory_excludes_warehouse_and_freight_lists()
    {
        var catalog = new CabinetItemCatalog(GameData.LoadDefault().Items);
        var character = new CharacterRecord(
            1,
            "x",
            "acc",
            0,
            0,
            0,
            1,
            Items:
            [
                new StoredItem(57, 10, -1, ObjectId: 100),
            ],
            Warehouse: [new StoredItem(57, 999, -1, ObjectId: 200)],
            Freight: [new StoredItem(365, 1, -1, ObjectId: 300)]);

        CabinetInventoryResponse response = CabinetProjection.ToInventory(character, catalog);
        Assert.Equal(10, response.Adena);
        Assert.Single(response.Items);
        Assert.Equal(100, response.Items[0].ObjectId);
    }
}