using Fineage.Game;
using Fineage.Game.Shops;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Shops;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Shop rules over the Net bridge: what a merchant list, a purchase, a sale, and a multisell hand the client,
/// plus every refusal that must not move adena. The retired V2 suite drove these through MessagePack frames;
/// here the world is the driver and the recorded <see cref="IWorldEventPublisher"/> traffic is the client.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetShopTests
{
    internal const int MerchantObjectId = 61000;
    internal const int MerchantNpcId = 30001;
    internal const int Adena = 57;
    internal const int Sword = 100;
    internal const int Potion = 200;
    internal const int Stone = 300;
    const int Anvil = 400;
    internal const int Blade = 500;

    [Fact]
    public async Task Buy_sell_and_multisell_move_adena_and_send_inventory_updates()
    {
        var clock = new MutableClock();
        WorldBench bench = Flat(clock, Kit((Adena, 1000), (Sword, 1)));
        BenchPlayer buyer = await bench.EnterAsync("buyer", "Buyer");
        await ShowMerchantAsync(buyer);

        await buyer.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        var list = LastBuyList(bench.Rec);
        Assert.Equal(1, list.ListId);
        Assert.Equal(40, list.Items.Single(item => item.ItemId == Potion).Price);
        Assert.Equal(-1, list.Items.Single(item => item.ItemId == Potion).Count);
        Assert.Equal(0, list.CastleTaxPercent);
        Assert.Equal(1000, LastBalance(bench.Rec).Adena);

        Assert.Null(await buyer.Buy(MerchantObjectId, 1, (Potion, 2)));
        var bought = LastInventory(bench.Rec);
        Assert.Contains(bought.Changes, row => row.ItemId == Adena && row.Count == 920);
        Assert.Contains(bought.Changes,
            row => row.ItemId == Potion && row.Count == 2 && row.Change == InventoryChange.Add);
        Assert.Equal(ShopProtocol.TransactionComplete, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(920, LastBalance(bench.Rec).Adena);

        Assert.Null(await buyer.Buy(MerchantObjectId, 1, (Potion, 100)));
        Assert.Equal(ShopProtocol.NotEnoughAdena, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(920, LastBalance(bench.Rec).Adena);

        await buyer.BypassAsync(0, $"npc_{MerchantObjectId}_Sell");
        var sell = LastSellList(bench.Rec);
        var sword = Assert.Single(sell.Items, item => item.ItemId == Sword);
        Assert.Equal(500, sword.Price);

        Assert.Null(await buyer.Sell(MerchantObjectId, (sword.ObjectId, 1)));
        var sold = LastInventory(bench.Rec);
        Assert.Contains(sold.Changes, row => row.ObjectId == sword.ObjectId && row.Change == InventoryChange.Remove);
        Assert.Contains(sold.Changes, row => row.ItemId == Adena && row.Count == 1420);
        Assert.Equal(ShopProtocol.TransactionComplete, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(1420, LastBalance(bench.Rec).Adena);

        await buyer.BypassAsync(0, $"npc_{MerchantObjectId}_Multisell 2");
        var multi = LastMultiSell(bench.Rec);
        Assert.False(multi.InventoryOnly);
        // The client echoes the entry id the list handed it, not the definition's ordinal.
        int entryId = multi.Entries[0].EntryId;
        Assert.Equal(200_000, entryId);
        Assert.Null(await buyer.MultiSell(MerchantObjectId, 2, entryId, 1));
        var exchanged = LastInventory(bench.Rec);
        Assert.Contains(exchanged.Changes,
            row => row.ItemId == Blade && row.EnchantLevel == 0 && row.Change == InventoryChange.Add);
        Assert.Equal(ShopProtocol.TransactionComplete, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(1320, LastBalance(bench.Rec).Adena);

        // The bag survived the round trip to the store.
        Assert.Equal(1320, buyer.Saved().Single(item => item.ItemId == Adena).Count);
    }

    [Fact]
    public async Task Weight_slots_and_limited_stock_refuse_without_taking_adena()
    {
        var clock = new MutableClock();
        WorldBench bench = Limited(clock);
        BenchPlayer actor = await bench.EnterAsync("limits", "Limits", Bag((Adena, 1000)));
        await ShowMerchantAsync(actor);

        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 7");
        var list = LastBuyList(bench.Rec);
        Assert.Equal(1, list.Items.Single(item => item.ItemId == Stone).Count);
        Assert.Equal(1000, LastBalance(bench.Rec).Adena);

        Assert.Null(await actor.Buy(MerchantObjectId, 7, (Anvil, 1)));
        Assert.Equal(ShopProtocol.WeightLimit, LastSystemMessage(bench.Rec).Id);
        NoInventoryUpdate(bench.Rec);
        Assert.Equal(1000, LastBalance(bench.Rec).Adena);

        Assert.Null(await actor.Buy(MerchantObjectId, 7, (Stone, 1)));
        Assert.Contains(LastInventory(bench.Rec).Changes,
            row => row.ItemId == Stone && row.Count == 1 && row.Change == InventoryChange.Add);
        Assert.Equal(ShopProtocol.TransactionComplete, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(0, LastBuyList(bench.Rec).Items.Single(item => item.ItemId == Stone).Count);
        Assert.Equal(950, LastBalance(bench.Rec).Adena);

        Assert.Null(await actor.Buy(MerchantObjectId, 7, (Stone, 1)));
        Assert.Equal(ShopProtocol.OutOfStock, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(950, LastBalance(bench.Rec).Adena);

        clock.Now = clock.Now.AddMinutes(2);
        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 7");
        Assert.Equal(1, LastBuyList(bench.Rec).Items.Single(item => item.ItemId == Stone).Count);
    }

    [Fact]
    public async Task Giran_buy_list_shows_base_tax_and_owner_tax()
    {
        var clock = new MutableClock();
        WorldBench bench = Flat(clock, Kit((Adena, 1000)), mapId: "giran", x: GiranTownX, y: GiranTownY, z: GiranTownZ);
        BenchPlayer actor = await bench.EnterAsync("taxed", "Taxed", x: GiranTownX, y: GiranTownY, z: GiranTownZ);
        await ShowMerchantAsync(actor);

        var castle = bench.World.FindCastle(3);
        Assert.NotNull(castle);

        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        var untaxedOwner = LastBuyList(bench.Rec);
        Assert.Equal(10, untaxedOwner.BaseTaxPercent);
        Assert.Equal(0, untaxedOwner.CastleTaxPercent);
        Assert.Equal(44, untaxedOwner.Items.Single(item => item.ItemId == Potion).Price);

        castle!.OwnerClanId = 8;
        castle.TaxPercent = 10;
        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        var taxed = LastBuyList(bench.Rec);
        Assert.Equal(10, taxed.CastleTaxPercent);
        Assert.Equal(48, taxed.Items.Single(item => item.ItemId == Potion).Price);

        // Mobius RequestBuyItem → Castle.addToTreasury: the castle share (10% of 40) lands in the treasury; Aden has
        // no owner, so Giran keeps all of it.
        Assert.Null(await actor.Buy(MerchantObjectId, 1, (Potion, 2)));
        Assert.Equal(8, castle.Treasury);
        var aden = bench.World.FindCastle(5)!;
        aden.OwnerClanId = 9;
        aden.TaxPercent = 50;
        Assert.Null(await actor.Buy(MerchantObjectId, 1, (Potion, 2)));
        Assert.Equal(8 + 4, castle.Treasury);
        Assert.Equal(4, aden.Treasury);
    }

    [Fact]
    public async Task A_full_bag_refuses_another_slot()
    {
        var rows = new List<(int, int)> { (Adena, 1000) };
        for (int i = 0; i < 79; i++)
            rows.Add((Sword, 1));

        WorldBench bench = Flat(new MutableClock(), Kit(rows.ToArray()));
        BenchPlayer actor = await bench.EnterAsync("full", "Full");
        await ShowMerchantAsync(actor);

        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        Assert.Null(await actor.Buy(MerchantObjectId, 1, (Potion, 1)));
        Assert.Equal(ShopProtocol.InventoryFull, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(1000, LastBalance(bench.Rec).Adena);
    }

    [Fact]
    public async Task A_purchase_needs_the_list_open_and_a_merchant_in_range()
    {
        WorldBench bench = Flat(new MutableClock(), Kit((Adena, 1000)));
        BenchPlayer actor = await bench.EnterAsync("idle", "Idle", Bag((Adena, 1000)));

        // No bypass first: the world refuses the buy rather than guessing which list was meant.
        Assert.Equal("bad_request", await actor.Buy(MerchantObjectId, 1, (Potion, 1)));

        await ShowMerchantAsync(actor);
        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        Assert.Equal("bad_request", await actor.Buy(MerchantObjectId, 2, (Potion, 1)));

        // Asking a missing NPC, and asking a shop from out of talk range, are both refusals.
        Assert.Equal(QuestProtocol.Npc, await actor.Buy(999_999, 1, (Potion, 1)));
        BenchPlayer far = await bench.EnterAsync("far", "Far", Bag((Adena, 1000)), x: 400_000, y: 400_000);
        Assert.NotNull(await far.Talk(MerchantObjectId)); // out of range: no page shown, no origin
        await far.BypassAsync(0, $"npc_{MerchantObjectId}_Buy 1");
        Assert.Equal("range", await far.Buy(MerchantObjectId, 1, (Potion, 1)));

        // A dead player cannot shop.
        Assert.True(bench.World.TrySetPlayerDead(actor.Ticket.CharacterId, true));
        Assert.Equal(InventoryProtocol.Dead, await actor.Buy(MerchantObjectId, 1, (Potion, 1)));
    }

    [Fact]
    public async Task Selling_requires_the_sell_window_and_a_sellable_row()
    {
        WorldBench bench = Flat(new MutableClock(), Kit((Adena, 1000), (Sword, 1)));
        BenchPlayer actor = await bench.EnterAsync("seller", "Seller");
        await ShowMerchantAsync(actor);

        int sword = actor.Slot(Sword);
        Assert.Equal("bad_request", await actor.Sell(MerchantObjectId, (sword, 1)));

        await actor.BypassAsync(0, $"npc_{MerchantObjectId}_Sell");
        Assert.Null(await actor.Sell(MerchantObjectId, (sword, 1)));
        Assert.Contains(LastInventory(bench.Rec).Changes,
            row => row.ObjectId == sword && row.Change == InventoryChange.Remove);
        Assert.Equal(1500, LastBalance(bench.Rec).Adena);

        // Adena is not sellable, and a second sale of the same row has nothing left to take.
        int adena = actor.Slot(Adena);
        Assert.Null(await actor.Sell(MerchantObjectId, (adena, 5)));
        Assert.Equal(ShopProtocol.NotTradable, LastSystemMessage(bench.Rec).Id);
        Assert.Null(await actor.Sell(MerchantObjectId, (sword, 1)));
        Assert.Equal(ShopProtocol.NotTradable, LastSystemMessage(bench.Rec).Id);
        Assert.Equal(1500, LastBalance(bench.Rec).Adena);
    }

    /// <summary>Giran Castle Town, inside the town zone whose tax castle is Giran (3).</summary>
    internal const int GiranTownX = 77170, GiranTownY = 147550, GiranTownZ = -3550;

    /// <summary>The merchant page with the shop links a player clicks (datapack merchant/30001.htm family):
    /// the buy/sell/multisell bypasses validate against it.</summary>
    internal static Fineage.Zone.NpcHtml.NpcHtmlCatalog MerchantHtml() =>
        Fineage.Zone.NpcHtml.NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["merchant/30001.htm"] = "<html><body><a action=\"bypass -h npc_%objectId%_Buy 1\">Buy</a> <a action=\"bypass -h npc_%objectId%_Buy 7\">Buy7</a> <a action=\"bypass -h npc_%objectId%_Sell\">Sell</a> <a action=\"bypass -h npc_%objectId%_Multisell 2\">Trade</a> <a action=\"bypass -h npc_%objectId%_Wear 1\">Wear</a></body></html>",
        });

    /// <summary>
    /// Shows the merchant page, exactly as a player's talk does, so the shop bypasses that follow
    /// validate with the merchant as origin (Mobius validateHtmlAction). Tests that click shop links
    /// call this before the first bypass; Buy/Sell packets themselves are separate opcodes.
    /// </summary>
    internal static async Task ShowMerchantAsync(BenchPlayer actor)
    {
        Assert.Null(await actor.Talk(MerchantObjectId));
    }

    internal static WorldBench Flat(
        MutableClock clock, GameData game, string mapId = "shop_flat", ulong? seed = null,
        int x = Spawns.HumanStartX, int y = Spawns.HumanStartY, int z = Spawns.HumanStartZ,
        BuyListCatalog? buyLists = null) =>
        new(LoadTestCombatSettings.Disabled, game, clock: () => clock.Now, spawns: MerchantSpawns(mapId, x, y, z), mapId: mapId,
            buyLists: buyLists ?? BuyLists(), multisells: MultiLists(), simulationSeed: seed,
            html: MerchantHtml(),
            bypasses: Fineage.Zone.NpcHtml.BypassRegistry.CreateDefault(MerchantHtml()));

    internal static WorldBench Limited(MutableClock clock) =>
        new(LoadTestCombatSettings.Disabled, GameData.From(Catalog(), new StarterKits([])),
            clock: () => clock.Now, spawns: MerchantSpawns("shop_flat"), mapId: "shop_flat",
            buyLists: LimitLists(), multisells: MultiLists(),
            html: MerchantHtml(),
            bypasses: Fineage.Zone.NpcHtml.BypassRegistry.CreateDefault(MerchantHtml()));

    static StoredItem[] Bag(params (int ItemId, int Count)[] rows) =>
        rows.Select(row => new StoredItem(row.ItemId, row.Count, -1)).ToArray();

    static Fineage.Zone.Spawns.SpawnCatalog MerchantSpawns(string mapId, int x = Spawns.HumanStartX, int y = Spawns.HumanStartY, int z = Spawns.HumanStartZ) =>
        Spawns.Merchant(MerchantObjectId, MerchantNpcId, x, y, z, mapId: mapId);

    /// <summary>The fighter's starter kit, so <see cref="WorldBench.EnterAsync"/> builds the bag from it.</summary>
    internal static GameData Kit(params (int ItemId, int Count)[] rows) =>
        GameData.From(Catalog(), new StarterKits(
        [
            new StarterKit(HumanClasses.Fighter,
                rows.Select(row => new StarterKitEntry(row.ItemId, row.Count, false)).ToArray())
        ]));

    static BuyListCatalog BuyLists() => BuyListCatalog.From(
    [
        new BuyListDefinition(1, [MerchantNpcId], [new BuyProduct(Potion, 40), new BuyProduct(Blade, 100)])
    ]);

    static BuyListCatalog LimitLists() => BuyListCatalog.From(
    [
        new BuyListDefinition(7, [MerchantNpcId],
        [
            new BuyProduct(Potion, 40),
            new BuyProduct(Stone, 50, maxCount: 1, restockMinutes: 1),
            new BuyProduct(Anvil, 10)
        ])
    ]);

    static MultiSellCatalog MultiLists() => MultiSellCatalog.From(
    [
        new MultiSellListDefinition(2, false, false, [MerchantNpcId],
        [
            new MultiSellEntry(2, [new MultiSellPart(Potion, 1), new MultiSellPart(Adena, 100)],
                [new MultiSellPart(Blade, 1)])
        ])
    ]);

    static ItemCatalog Catalog() => new(
    [
        new ItemTemplate(Adena, "Adena", ItemKind.Etc, BodySlot.None, "icon.adena", Stackable: true,
            ReferencePrice: 1, Sellable: false),
        new ItemTemplate(Sword, "Sword", ItemKind.Weapon, BodySlot.RightHand, "icon.sword", WeaponType.Sword,
            ReferencePrice: 1000, Weight: 100),
        new ItemTemplate(Potion, "Potion", ItemKind.Etc, BodySlot.None, "icon.potion", Stackable: true,
            ReferencePrice: 40, Weight: 1),
        new ItemTemplate(Stone, "Stone", ItemKind.Etc, BodySlot.None, "icon.stone", Stackable: true,
            ReferencePrice: 50, Weight: 1),
        new ItemTemplate(Anvil, "Anvil", ItemKind.Etc, BodySlot.None, "icon.anvil", ReferencePrice: 10,
            Weight: 5_000_000),
        new ItemTemplate(Blade, "Blade", ItemKind.Weapon, BodySlot.RightHand, "icon.blade", WeaponType.Sword,
            ReferencePrice: 2000, Weight: 100)
    ]);

    internal static Fineage.Protocol.BuyListMsg LastBuyList(NetBridgeRecorder rec) =>
        Assert.IsType<Fineage.Protocol.BuyListMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutBuyList)).Last()[1]);

    internal static Fineage.Protocol.SellListMsg LastSellList(NetBridgeRecorder rec) =>
        Assert.IsType<Fineage.Protocol.SellListMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSellList)).Last()[1]);

    internal static Fineage.Protocol.MultiSellListMsg LastMultiSell(NetBridgeRecorder rec) =>
        Assert.IsType<Fineage.Protocol.MultiSellListMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutMultiSellList)).Last()[1]);

    static Fineage.Protocol.ShopBalanceMsg LastBalance(NetBridgeRecorder rec) =>
        Assert.IsType<Fineage.Protocol.ShopBalanceMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutShopBalance)).Last()[1]);

    static InventoryUpdateMsg LastInventory(NetBridgeRecorder rec) =>
        Assert.IsType<InventoryUpdateMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)).Last()[1]);

    internal static SystemMessageMsg LastSystemMessage(NetBridgeRecorder rec) =>
        Assert.IsType<SystemMessageMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]);

    static void NoInventoryUpdate(NetBridgeRecorder rec) =>
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)));
}
