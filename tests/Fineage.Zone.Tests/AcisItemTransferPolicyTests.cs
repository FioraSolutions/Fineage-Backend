using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1011 PR 2: shared aCis C6 item transfer policy across economy paths.</summary>
[Trait("Category", "Integration")]
public sealed class AcisItemTransferPolicyTests
{
    const int KeeperObjectId = 61001;
    const int Adena = 57;
    const int HeroBlade = 6611;
    const int QuestClub = 1335;
    const int ShadowBlade = 8821;
    const int Sword = 1;
    const int WolfCollar = 2375;
    const int WolfFood = 2515;
    static readonly CancellationToken Ct = CancellationToken.None;

    static WorldBench Open()
    {
        var map = new SpawnMapDefinition(
            SpawnCatalog.DefaultMapId,
            true,
            [
                new SpawnNpcDefinition(
                    KeeperObjectId, 30005, "Wilford", 0, 0, 0, 0, false, 100, 80f, 40f, 60, 0,
                    "Warehouse Keeper", "Warehouse",
                    Lethalable: true)
            ]);
        var catalog = Fineage.Zone.NpcHtml.NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["warehouse/30005.htm"] = "<html><body><a action=\"bypass -h npc_%objectId%_Chat 1\">Private</a></body></html>",
            ["warehouse/30005-1.htm"] =
                "<html><body><a action=\"bypass -h npc_%objectId%_DepositP\">Deposit</a> <a action=\"bypass -h npc_%objectId%_package_deposit\">Freight</a></body></html>",
        });
        return new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [SpawnCatalog.DefaultMapId] = map }),
            html: catalog,
            bypasses: Fineage.Zone.NpcHtml.BypassRegistry.CreateDefault(catalog));
    }

    static async Task OpenPrivateWarehouseAsync(BenchPlayer actor)
    {
        Assert.Null(await actor.Talk(KeeperObjectId));
        Assert.Null(await actor.BypassAsync(0, $"npc_{KeeperObjectId}_Chat 1"));
        Assert.Null(await actor.BypassAsync(0, $"npc_{KeeperObjectId}_DepositP"));
    }

    static async Task OpenFreightSendAsync(BenchPlayer sender, string altName)
    {
        Assert.Equal(CreateCharacterStatus.Ok, sender.Store.TryAddCharacter(
            sender.Ticket.Account, altName, HumanClasses.Fighter, 0, 0, out _,
            [new StoredItem(Adena, 100, -1)], hasPosition: true, x: 0, y: 0, z: 0));
        Assert.Null(await sender.Talk(KeeperObjectId));
        Assert.Null(await sender.BypassAsync(0, $"npc_{KeeperObjectId}_Chat 1"));
        Assert.Null(await sender.BypassAsync(0, $"npc_{KeeperObjectId}_package_deposit"));
    }

    [Fact]
    public async Task Hero_weapon_cannot_deposit_trade_or_freight()
    {
        var bench = Open();
        var hero = await bench.EnterAsync(
            "hero", "Hero",
            items: [new StoredItem(Adena, 5000, -1)],
            x: 0, y: 0, z: 0);
        Assert.Null(await hero.World.TryGiveItemAsync(hero.Session, HeroBlade, 1, Ct));
        int bladeId = hero.Slot(HeroBlade);

        await OpenPrivateWarehouseAsync(hero);
        Assert.Null(await hero.Deposit(KeeperObjectId, (bladeId, 1)));
        Assert.Equal(NpcServiceProtocol.CannotStore, LastSystemMessageId(bench));
        Assert.Equal(1, hero.Inventory.CountOf(HeroBlade));

        await OpenFreightSendAsync(hero, "Alt");
        var alt = hero.Store.List(hero.Ticket.Account)!.First(c => c.Name == "Alt");
        Assert.Null(await hero.World.TryPackageSendAsync(hero.Session, alt.Id, [new WarehouseLine(bladeId, 1)], Ct));
        Assert.Equal(NpcServiceProtocol.CannotStore, LastSystemMessageId(bench));
        Assert.Equal(1, hero.Inventory.CountOf(HeroBlade));

        var partner = await bench.EnterAsync("hero2", "Buddy", items: [new StoredItem(Adena, 100, -1)], x: 10, y: 0, z: 0);
        Assert.Null(await hero.World.TryTradeRequestAsync(
            hero.Session, new TradeRequestMsg { TargetObjectId = partner.ObjectId }, Ct));
        Assert.Null(await hero.World.TryTradeAnswerAsync(
            partner.Session, new TradeAnswerRequestMsg { RequestorObjectId = hero.ObjectId, Response = 1 }, Ct));
        Assert.Equal(TradeProtocol.Item, await hero.World.TryTradeAddItemAsync(
            hero.Session, new TradeAddItemRequestMsg { InventoryObjectId = bladeId, Count = 1 }, Ct));
    }

    [Fact]
    public async Task Augmented_item_may_use_private_warehouse_but_not_freight()
    {
        var bench = Open();
        var actor = await bench.EnterAsync(
            "aug", "Aug",
            items: [new StoredItem(Adena, 5000, -1)],
            x: 0, y: 0, z: 0);
        Assert.Null(await actor.World.TryGiveItemAsync(actor.Session, Sword, 1, Ct));
        var sword = actor.Inventory.Items.Single(i => i.ItemId == Sword);
        actor.Inventory.SetAugmentation(sword, 14561, 0);

        await OpenPrivateWarehouseAsync(actor);
        Assert.Null(await actor.Deposit(KeeperObjectId, (sword.ObjectId, 1)));
        Assert.Equal(1, actor.Player.Warehouse!.Items.Where(i => i.ItemId == Sword).Sum(i => i.Count));

        await OpenFreightSendAsync(actor, "Alt2");
        var alt = actor.Store.List(actor.Ticket.Account)!.First(c => c.Name == "Alt2");
        Assert.Null(await actor.World.TryPackageSendAsync(
            actor.Session, alt.Id, [new WarehouseLine(sword.ObjectId, 1)], Ct));
        Assert.Equal(NpcServiceProtocol.CannotStore, LastSystemMessageId(bench));
    }

    [Fact]
    public async Task Quest_item_cannot_drop_or_destroy()
    {
        var bench = Open();
        var actor = await bench.EnterAsync(
            "quest", "Quest",
            items: [new StoredItem(QuestClub, 1, -1)],
            x: 0, y: 0, z: 0);
        int obj = actor.Slot(QuestClub);
        Assert.Equal("bad_request", await actor.World.TryDropItemAsync(actor.Session, obj, 1, 0, 0, 0, Ct));
        Assert.Equal("bad_request", await actor.World.TryDestroyItemAsync(actor.Session, obj, 1, Ct));
        Assert.Equal(1, actor.Inventory.CountOf(QuestClub));
    }

    [Fact]
    public async Task Shadow_weapon_not_listed_for_freight_send()
    {
        var bench = Open();
        var actor = await bench.EnterAsync(
            "shadow", "Shadow",
            items: [new StoredItem(Adena, 5000, -1)],
            x: 0, y: 0, z: 0);
        Assert.Null(await actor.World.TryGiveItemAsync(actor.Session, ShadowBlade, 1, Ct));
        await OpenFreightSendAsync(actor, "Alt3");
        var alt = actor.Store.List(actor.Ticket.Account)!.First(c => c.Name == "Alt3");
        Assert.Null(await actor.World.TryPackageSendableListAsync(actor.Session, alt.Id, Ct));
        var list = Assert.IsType<PackageSendableListMsg>(Last(bench, FanoutPackageSendableList)[1]);
        Assert.DoesNotContain(list.Items, row => row.ItemId == ShadowBlade);
    }

    [Fact]
    public async Task Pet_cannot_carry_hero_or_augmented_items()
    {
        var bench = Open();
        var owner = await bench.EnterAsync(
            "pet", "Pet",
            items: [new StoredItem(Adena, 1000, -1), new StoredItem(WolfCollar, 1, -1), new StoredItem(WolfFood, 5, -1)],
            level: 20,
            x: 46_045, y: 41_251, z: -3440);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await owner.Use(owner.Slot(WolfCollar)));
        bench.World.ResolvePendingHitNow(owner.Player);
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));

        Assert.Null(await owner.World.TryGiveItemAsync(owner.Session, HeroBlade, 1, Ct));
        int heroObj = owner.Slot(HeroBlade);
        Assert.Null(await owner.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.GiveItem, ItemObjectId = heroObj, Count = 1 }, Ct));

        Assert.Null(await owner.World.TryGiveItemAsync(owner.Session, Sword, 1, Ct));
        var sword = owner.Inventory.Items.Single(i => i.ItemId == Sword);
        owner.Inventory.SetAugmentation(sword, 14561, 0);
        Assert.Null(await owner.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.GiveItem, ItemObjectId = sword.ObjectId, Count = 1 }, Ct));
    }

    [Fact]
    public async Task Hero_weapon_never_drops_on_pk_death()
    {
        var rules = DeathDropRules.Parse("""
            {
              "karmaDropLimit": 10, "karmaRateDrop": 100, "karmaRateDropItem": 100,
              "karmaRateDropEquip": 100, "karmaRateDropEquipWeapon": 100,
              "karmaPkLimit": 5,
              "nonDroppableItemIds": [57]
            }
            """);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            deathDrop: rules, deathRandom: new AlwaysLow());
        var (_, killer) = await kit.EnterAsync(classId: 0, race: 0, x: 49_000, y: 50_000, z: -3000);
        var (_, victim) = await kit.EnterAsync(classId: 0, race: 0, x: 49_030, y: 50_000, z: -3000);
        victim.Karma = 500;
        victim.PkKills = 5;
        foreach (var row in victim.Inventory!.Items.ToList())
            victim.Inventory.Remove(row);
        Assert.Null(await kit.World.TryGiveItemAsync(victim.Session!, HeroBlade, 1, Ct));
        kit.World.KillPlayerByNpcOnStep(victim, killer);
        Assert.Equal(1, victim.Inventory.CountOf(HeroBlade));
        Assert.Empty(kit.World.GroundObjectIds());
    }

    const string FanoutPackageSendableList = "FanoutPackageSendableList";
    const string FanoutSystemMessage = "FanoutSystemMessage";

    sealed class AlwaysLow : Random
    {
        public override int Next(int maxValue) => 0;
    }

    static object?[] Last(WorldBench bench, string method) => bench.Rec.Of(method).Last();

    static int LastSystemMessageId(WorldBench bench)
    {
        var call = Last(bench, FanoutSystemMessage);
        return Assert.IsType<SystemMessageMsg>(call[1]).Id;
    }
}