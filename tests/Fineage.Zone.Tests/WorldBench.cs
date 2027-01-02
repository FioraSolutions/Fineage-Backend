using Fineage.Game;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.Net;
using Fineage.Zone.Punishment;
using Fineage.Zone.Chat;
using Fineage.Zone.FourSepulchers;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// A <see cref="ZoneWorld"/> with in-memory players and every <see cref="IWorldEventPublisher"/> call recorded.
/// Feature rules assert on the recorded Net fanout instead of reading MessagePack frames, so a test states
/// what the client receives without dragging in the retired V2 wire.
/// </summary>
internal sealed class WorldBench : IDisposable
{
    public MutableAppliedCommandReleaseObserver AppliedCommandRelease { get; } = new();

    public WorldBench(
        LoadTestCombatSettings loadTestCombat,
        GameData? game = null,
        Func<DateTimeOffset>? clock = null,
        Fineage.Zone.Geo.GeoEngine? geo = null,
        IAoi? aoi = null,
        Random? deathRandom = null,
        Fineage.Game.DeathRuleCatalog? deathRules = null,
        Fineage.Game.Services.ItemWeights? weights = null,
        Random? enchantRandom = null,
        bool expertisePenalty = TestHostDefaults.ProductionExpertisePenalty,
        bool trainerSpLearn = TestHostDefaults.ProductionTrainerSpLearn,
        Fineage.Zone.Spawns.SpawnCatalog? spawns = null,
        string? mapId = null,
        Fineage.Game.Shops.BuyListCatalog? buyLists = null,
        Fineage.Game.Shops.MultiSellCatalog? multisells = null,
        Fineage.Zone.NpcHtml.NpcHtmlCatalog? html = null,
        Fineage.Zone.NpcHtml.BypassRegistry? bypasses = null,
        Fineage.Game.Services.TeleportCatalog? teleports = null,
        int? teleportOffset = null,
        Fineage.Zone.Bosses.BossSchedule? bosses = null,
        Random? bossRandom = null,
        Fineage.Zone.Siege.SiegeSettings? siege = null,
        Fineage.Zone.Olympiad.OlympiadSettings? olympiadSettings = null,
        Fineage.Zone.SevenSigns.SevenSignsEngine? sevenSigns = null,
        Fineage.Zone.SevenSigns.SevenSignsFestivalRuntime? festivalRuntime = null,
        Fineage.Zone.Dungeons.DungeonCatalog? dungeons = null,
        Fineage.Zone.Dungeons.DungeonAccessOptions? dungeonAccess = null,
        Fineage.Zone.DimensionalRift.DimensionalRiftCatalog? dimensionalRift = null,
        Fineage.Zone.DimensionalRift.DimensionalRiftSettings? dimensionalRiftSettings = null,
        Random? combatRandom = null,
        Random? dropRandom = null,
        Fineage.Zone.Drops.DropCatalog? dropCatalog = null,
        Fineage.Zone.Manor.ManorSettings? manor = null,
        Random? manorRandom = null,
        Random? fishingRandom = null,
        Random? petRandom = null,
        Fineage.Zone.Olympiad.OlympiadBoard? olympiad = null,
        bool includeEnabledMaps = false,
        bool allowAmbientBoats = true,
        Fineage.Game.Services.GmTeleportCatalog? gmTeleports = null,
        ulong? simulationSeed = null,
        Fineage.Zone.Simulation.IRegionExecutor? regionExecutor = null,
        Fineage.Zone.Simulation.ISimulationObserver? simulationObserver = null,
        Fineage.Game.Economy.MemoryLedgerJournal? ledgerJournal = null,
        Fineage.Game.Economy.ILedgerJournal? journal = null,
        PunishmentManager? punishments = null,
        Fineage.Zone.RaidBossPoints.RaidBossPointsManager? raidBossPoints = null,
        IAccountStore? accounts = null,
        MemoryAccountStore? store = null,
        ZoneAdminPolicy? adminPolicy = null,
        Fineage.Game.Services.MapRegionCatalog? mapRegions = null,
        ChatSettings? chatSettings = null,
        string? zoneId = null,
        IAppliedCommandReleaseObserver? appliedCommandReleaseObserver = null,
        bool honorRegionWorkersEnvironment = false,
        int playerSpawnProtectionSeconds = 0,
        bool forbidSyncAccountStoreOnSimulationThread = false,
        int economyPersistQueueCapacity = EconomyPersistService.DefaultQueueCapacity,
        FourSepulchersManager? fourSepulchers = null)
    {
        appliedCommandReleaseObserver ??= AppliedCommandRelease;
        Game = game ?? TestCatalogs.Game;
        // A restart test hands the previous bench's store in, so the new world loads what the old one committed.
        Store = store ?? MemoryAccountStore.InMemory();
        Ledger = ledgerJournal ?? new Fineage.Game.Economy.MemoryLedgerJournal();
        Journal = journal ?? Ledger;
        Now = clock ?? (() => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        Store.Clock = Now;
        IRegionExecutor resolvedExecutor = regionExecutor ??
            (honorRegionWorkersEnvironment
                ? ZoneSimulationSettings.RegionExecutor(ZoneSimulationSettings.RegionWorkers)
                : SequentialRegionExecutor.Instance);
        World = new ZoneWorld(
            loadTestCombat: loadTestCombat,
            expertisePenalty: expertisePenalty,
            trainerSpLearn: trainerSpLearn,
            aoi: aoi ?? new RangeAoi(1_000),
            game: Game,
            accounts: accounts ?? Store,
            clock: Now,
            geo: geo ?? Fineage.Zone.Geo.GeoEngine.Empty,
            deathRules: deathRules,
            deathRandom: deathRandom,
            weights: weights,
            enchantRandom: enchantRandom,
            spawnCatalog: spawns,
            activeMapId: mapId,
            buyLists: buyLists,
            multisells: multisells,
            html: html,
            bypasses: bypasses,
            teleports: teleports,
            teleportOffset: teleportOffset,
            bosses: bosses,
            bossRandom: bossRandom,
            siege: siege,
            olympiadSettings: olympiadSettings,
            olympiad: olympiad,
            sevenSigns: sevenSigns,
            festivalRuntime: festivalRuntime,
            dungeons: dungeons,
            dungeonAccess: dungeonAccess,
            dimensionalRift: dimensionalRift,
            dimensionalRiftSettings: dimensionalRiftSettings,
            combatRandom: combatRandom,
            dropRandom: dropRandom,
            dropCatalog: dropCatalog,
            manor: manor,
            manorRandom: manorRandom,
            fishingRandom: fishingRandom,
            petRandom: petRandom,
            includeEnabledMaps: includeEnabledMaps,
            allowAmbientBoats: allowAmbientBoats,
            gmTeleports: gmTeleports,
            simulationSeed: simulationSeed,
            regionExecutor: resolvedExecutor,
            simulationObserver: simulationObserver,
            ledgerJournal: Journal,
            punishments: punishments,
            raidBossPoints: raidBossPoints,
            adminPolicy: adminPolicy ?? ZoneTestAdminPolicy.DefaultWorldGate,
            mapRegions: mapRegions,
            chatSettings: chatSettings,
            appliedCommandReleaseObserver: appliedCommandReleaseObserver,
            playerSpawnProtectionSeconds: playerSpawnProtectionSeconds,
            forbidSyncAccountStoreOnSimulationThread: forbidSyncAccountStoreOnSimulationThread,
            economyPersistQueueCapacity: economyPersistQueueCapacity,
            fourSepulchers: fourSepulchers
);
        if (zoneId != null)
            World.SessionOwner = zoneId;

        (Bridge, Rec) = NetBridgeRecorder.Create();
        World.NetBridge = Bridge;
        World.StartEconomyPersist();
        DisposeTestOwnersAttribute.Own(this);
    }

    public void Dispose() => World.Dispose();

    public GameData Game { get; }
    public MemoryAccountStore Store { get; }
    public Fineage.Game.Economy.MemoryLedgerJournal Ledger { get; }
    /// <summary>The journal the world actually writes through, which may be a durable one the test supplies.</summary>
    public Fineage.Game.Economy.ILedgerJournal Journal { get; }
    public ZoneWorld World { get; }
    public IWorldEventPublisher Bridge { get; }
    public NetBridgeRecorder Rec { get; }
    public Func<DateTimeOffset> Now { get; }

    int _n;

    /// <summary>Creates a character with the starter kit, optional gear override, and enters the world.</summary>
    public async Task<BenchPlayer> EnterAsync(
        string? account = null,
        string? name = null,
        StoredItem[]? items = null,
        int classId = HumanClasses.Fighter,
        int race = 0,
        int sex = 0,
        int level = 1,
        int x = 46045,
        int y = 41251,
        int z = -3440,
        bool clearRecorder = true,
        IReadOnlyList<Fineage.Game.Quests.QuestSaveRow>? quests = null)
    {
        _n++;
        string acct = account ?? "bench" + _n;
        string who = name ?? "Hero" + _n;

        var login = new LoginService(
            Store,
            new ZoneTicketStore(Store, World.SessionOwner),
            WorldStatePunishments.Gate(Store),
            LoginServiceDependencies.Create(Now));
        if (!Store.AccountExists(acct))
            Assert.True(login.Register(acct, "passpass1234").Ok);

        // Created through the store rather than the lobby on purpose: the lobby refuses a race that does not match
        // the class, but equip-condition tests need such a character to prove the item rule itself denies the equip.
        var existing = Store.FindByName(acct, who);
        int characterId;
        if (existing != null)
        {
            // Re-entry of a character that already logged out: keep whatever it persisted.
            characterId = existing.Id;
            if (items is { Length: > 0 })
                Assert.True(Store.TryReplaceItems(acct, characterId, default, items));
            Assert.True(Store.TrySavePresence(acct, characterId, default, x, y, z, null));
        }
        else
        {
            // An empty array means "start from the class kit"; a non-empty one is the whole bag.
            var kit = items is { Length: > 0 }
                ? items
                : Game.StarterKits.Contains(classId)
                    ? CharacterInventory.Rows(Game.CreateStarterInventory(classId))
                    : [];
            var status = Store.TryAddCharacter(
                acct, who, classId, race, sex, out var created, kit,
                hasPosition: true, x: x, y: y, z: z, level: level);
            Assert.Equal(CreateCharacterStatus.Ok, status);
            characterId = created!.Id;
        }

        if (quests != null)
            Assert.True(Store.TryReplaceQuests(acct, characterId, default, quests));

        var play = login.Select(acct, characterId);
        Assert.True(play.Ok && play.Value != null, play.Message);
        HandoffTicket ticket = play.Value!;

        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, Store, World.SessionOwner, ticket, Now(), World, ticket.Race, ticket.Sex);
        Assert.True(await World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(World.TryGetLivePlayer(session, out var player));
        if (clearRecorder)
            Rec.Calls.Clear();

        return new BenchPlayer(World, Store, session, player, ticket);
    }
}

/// <summary>One entered player plus the store, for save/restore assertions.</summary>
internal sealed class BenchPlayer
{
    public BenchPlayer(ZoneWorld world, MemoryAccountStore store, ZoneSession session, ZoneEntity player, HandoffTicket ticket)
    {
        World = world;
        Store = store;
        Session = session;
        Player = player;
        Ticket = ticket;
    }

    public ZoneWorld World { get; }
    public MemoryAccountStore Store { get; }
    public ZoneSession Session { get; }
    public ZoneEntity Player { get; }
    public HandoffTicket Ticket { get; }

    public int ObjectId => Session.ObjectId;

    /// <summary>Clan the player leads, when a suite seeds one directly in the store.</summary>
    public int ClanId { get; set; }
    public PlayerInventory Inventory => Player.Inventory!;

    /// <summary>Object id of the single bag row holding <paramref name="itemId"/>.</summary>
    public int Slot(int itemId) => Inventory.Items.Single(item => item.ItemId == itemId).ObjectId;

    public int[] Slots(int itemId) => Inventory.Items.Where(item => item.ItemId == itemId).Select(item => item.ObjectId).ToArray();

    /// <summary>Item rows as persisted, so a test can prove the write happened before leave.</summary>
    public IReadOnlyList<StoredItem> Saved() => Store.FindById(Ticket.Account, Ticket.CharacterId)!.Items!;

    /// <summary>The whole persisted record, for progress and journal assertions.</summary>
    public CharacterRecord SavedRecord() => Store.FindById(Ticket.Account, Ticket.CharacterId)!;

    public Task<string?> Use(int objectId) =>
        World.TryUseItemAsync(Session, objectId, CancellationToken.None);

    public Task<string?> Unequip(int paperdollSlot) =>
        World.TryUnequipItemAsync(Session, paperdollSlot, CancellationToken.None);

    /// <summary>Teleports without the walk, for tests that only care about being in talk range.</summary>
    public void MoveTo(int x, int y, int z)
    {
        Player.X = x;
        Player.Y = y;
        Player.Z = z;
        Session.X = x;
        Session.Y = y;
        Session.Z = z;
    }

    public Task<string?> Talk(int npcObjectId) =>
        World.TryNpcTalkAsync(Session, npcObjectId, CancellationToken.None);

    public Task<string?> QuestEvent(int npcObjectId, int questId, string eventName) =>
        World.TryQuestEventAsync(Session, npcObjectId, questId, eventName, CancellationToken.None);

    public Task<string?> AbortQuest(int questId) =>
        World.TryQuestAbortAsync(Session, questId, CancellationToken.None);

    public Task<string?> BypassAsync(int npcObjectId, string command) =>
        World.TryBypassAsync(Session, npcObjectId, command, CancellationToken.None);

    public Task<string?> Buy(int npcObjectId, int listId, params (int ItemId, int Count)[] rows)
    {
        var items = rows.Select(row => new Fineage.Game.Shops.ShopLine(row.ItemId, row.Count)).ToArray();
        return World.TryBuyAsync(Session, npcObjectId, listId, items, CancellationToken.None);
    }

    public Task<string?> Sell(int npcObjectId, params (int ObjectId, int Count)[] rows)
    {
        var items = rows.Select(row => new Fineage.Game.Shops.ShopObjectLine(row.ObjectId, row.Count)).ToArray();
        return World.TrySellAsync(Session, npcObjectId, items, CancellationToken.None);
    }

    public Task<string?> MultiSell(int npcObjectId, int listId, int entryId, int amount) =>
        World.TryMultiSellAsync(Session, npcObjectId, listId, entryId, amount, CancellationToken.None);

    public Task<string?> Preview(int npcObjectId, int listId, params int[] itemIds) =>
        World.TryPreviewAsync(Session, npcObjectId, listId, itemIds, CancellationToken.None);

    /// <summary>Picks a gatekeeper destination, the same call the teleport page's link lands on.</summary>
    public Task<string?> Teleport(int npcObjectId, string listName, int locationId) =>
        World.TryTeleportSelectAsync(Session, npcObjectId, listName, locationId, CancellationToken.None);

    public Task<string?> Deposit(int npcObjectId, params (int ObjectId, int Count)[] rows)
    {
        var lines = rows.Select(row => new Fineage.Game.Services.WarehouseLine(row.ObjectId, row.Count)).ToArray();
        return World.TryWarehouseDepositAsync(Session, npcObjectId, lines, CancellationToken.None);
    }

    public Task<string?> Withdraw(int npcObjectId, params (int ObjectId, int Count)[] rows)
    {
        var lines = rows.Select(row => new Fineage.Game.Services.WarehouseLine(row.ObjectId, row.Count)).ToArray();
        return World.TryWarehouseWithdrawAsync(Session, npcObjectId, lines, CancellationToken.None);
    }

    public Task<string?> SupportMagic(int npcObjectId) =>
        World.TrySupportMagicAsync(Session, npcObjectId, CancellationToken.None);

    public Task<string?> GiveBlessing(int npcObjectId) =>
        World.TryGiveBlessingAsync(Session, npcObjectId, CancellationToken.None);
}
