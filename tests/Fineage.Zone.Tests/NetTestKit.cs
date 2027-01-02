using Fineage.Protocol;
using System.Reflection;
using Fineage.Game;
using Fineage.Accounts;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;
using Fineage.Zone.Net;
using Fineage.Zone.Chat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Records every <see cref="IWorldEventPublisher"/> call (method name + args) for Net fanout assertions.</summary>
[Trait("Category", "Integration")]
public class NetBridgeRecorder : DispatchProxy
{
    public readonly List<(string Method, object?[] Args)> Calls = [];

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        string name = method?.Name ?? "";
        args ??= [];
        // Prepare* returns the deferred half of the matching Fanout*; record that call when it is sent.
        if (method?.ReturnType == typeof(PreparedFanout))
        {
            string sent = "Fanout" + name["Prepare".Length..];
            object?[] captured = args;
            return new PreparedFanout(() => Record(sent, captured), KnownlistAudience(captured));
        }

        if (method?.ReturnType == typeof(Action))
        {
            string sent = "Fanout" + name["Prepare".Length..];
            object?[] captured = args;
            return (Action)(() => Record(sent, captured));
        }

        Record(name, args);
        return method?.ReturnType == typeof(bool) ? false : null;
    }

    void Record(string method, object?[] args)
    {
        lock (Calls)
            Calls.Add((method, args));
    }

    static int[] KnownlistAudience(object?[] args)
    {
        if (args.Length < 3)
            return [];
        int self = (int)args[0]!;
        var added = (IReadOnlyList<int>)args[1]!;
        var removed = (IReadOnlyList<int>)args[2]!;
        var audience = new HashSet<int> { self };
        foreach (int id in added)
            audience.Add(id);
        foreach (int id in removed)
            audience.Add(id);
        return [.. audience];
    }

    public List<object?[]> Of(string method)
    {
        lock (Calls)
            return Calls.Where(c => c.Method == method).Select(c => c.Args).ToList();
    }

    /// <summary>Every NPC dialog page the world fanned out, in send order (opcode <c>NpcHtml</c>).</summary>
    public List<NpcHtmlMsg> Html()
    {
        lock (Calls)
            return Calls.Where(c => c.Method == nameof(IWorldEventPublisher.FanoutNpcHtml))
                .Select(c => c.Args[1]).OfType<NpcHtmlMsg>().ToList();
    }

    /// <summary>The last NPC dialog page sent — the page a client would be looking at.</summary>
    public NpcHtmlMsg? LastHtml() => Html() is { Count: > 0 } pages ? pages[^1] : null;

    /// <summary>Every line an NPC or creature said, in send order (opcode <c>CreatureSay</c>).</summary>
    public List<CreatureSayMsg> Says()
    {
        lock (Calls)
            return Calls.Where(c => c.Method == nameof(IWorldEventPublisher.FanoutCreatureSay))
                .Select(c => c.Args[1]).OfType<CreatureSayMsg>().ToList();
    }

    internal static (IWorldEventPublisher Bridge, NetBridgeRecorder Recorder) Create()
    {
        var bridge = DispatchProxy.Create<IWorldEventPublisher, NetBridgeRecorder>();
        return (bridge, (NetBridgeRecorder)(object)bridge);
    }
}

/// <summary>Elven Village style world with Interlude starter-kit characters entered through <see cref="ZoneWorld.TryEnterAsync"/>.</summary>
internal sealed class NetTestKit : IDisposable
{
    /// <summary>Elven starter spawn (inside <c>elf_start_peace1</c>; fine for PvE vs mobs, not PvP).</summary>
    public const int ElfX = 46045, ElfY = 41251, ElfZ = -3440;

    /// <summary>Gludio outskirts — outside every peace polygon (aCis PvP / duel tests).</summary>
    public const int CombatX = 49_000, CombatY = 50_000, CombatZ = -3000;
    public MemoryAccountStore Store { get; }
    public GameData Game { get; }
    public ZoneWorld World { get; }

    public Fineage.Game.Economy.MemoryLedgerJournal Ledger { get; } = new();
    public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    int _n;

    /// <summary>
    /// Moves <see cref="Now"/> to the first simulation tick at or after <paramref name="unixMs"/>. Stages run at tick
    /// time, so that is the tick a deadline at <paramref name="unixMs"/> is honoured on.
    /// </summary>
    /// <summary>
    /// Let the Mobius 2500 ms sit/stand lock (<c>SitDownTask</c> / <c>StandUpTask</c>) run out: move the clock past it and
    /// run one simulation tick, which completes the transition.
    /// </summary>
    public async Task FinishSitTransitionAsync()
    {
        AdvanceToTickCovering(Now.ToUnixTimeMilliseconds() + ActionProtocol.SitTransitionMillis);
        // The production scheduler step (the same stage list the live loop runs), not the test-only combat aggregate.
        World.StepSimulationWithoutEconomyWait();
        await Task.CompletedTask;
    }

    public void AdvanceToTickCovering(long unixMs)
    {
        long step = ZoneSimulationSettings.StepMilliseconds;
        Now = DateTimeOffset.FromUnixTimeMilliseconds(Math.DivRem(unixMs, step, out long rest) * step + (rest > 0 ? step : 0));
    }

    public NetTestKit(
        LoadTestCombatSettings loadTestCombat,
        Fineage.Zone.Spawns.SpawnCatalog? spawns = null,
        string? map = null,
        Fineage.Zone.Geo.GeoEngine? geo = null,
        Fineage.Zone.Interest.IAoi? aoi = null,
        Random? deathRandom = null,
        Random? combatRandom = null,
        Random? serviceRandom = null,
        Random? spawnRandom = null,
        Random? dropRandom = null,
        Fineage.Zone.Drops.DropCatalog? dropCatalog = null,
        Fineage.Game.DeathRuleCatalog? deathRules = null,
        Fineage.Game.KarmaLossCatalog? karmaLoss = null,
        Fineage.Game.Services.DeathDropRules? deathDrop = null,
        Fineage.Game.Services.ItemWeights? weights = null,
        MemoryAccountStore? store = null,
        Fineage.Zone.Simulation.IRegionPartition? regions = null,
        Fineage.Zone.Simulation.ISimulationObserver? simulationObserver = null,
        ulong? simulationSeed = null,
        Fineage.Zone.Simulation.IRegionExecutor? regionExecutor = null,
        Fineage.Zone.Bosses.BossSchedule? bosses = null,
        ZoneRates? rates = null,
        Func<DateTimeOffset>? clock = null,
        bool allowAmbientBoats = true,
        ZoneGameTime? gameTime = null,
        Fineage.Zone.Combat.SkillEffectCatalog? skillEffects = null,
        ZoneAdminPolicy? adminPolicy = null,
        ChatSettings? chatSettings = null,
        AttackWireSettings? attackWireSettings = null,
        GameData? game = null,
        bool expertisePenalty = TestHostDefaults.ProductionExpertisePenalty,
        bool trainerSpLearn = TestHostDefaults.ProductionTrainerSpLearn,
        /// <summary>
        /// When false (default), NetTestKit always uses <see cref="SequentialRegionExecutor"/> so parallel xUnit
        /// cases are not affected by another test's <c>FINEAGE_ZONE_REGION_WORKERS</c>. Opt in only when exercising
        /// that env wiring.
        /// </summary>
        bool honorRegionWorkersEnvironment = false,
        int playerSpawnProtectionSeconds = 0)
    {
        Game = game ?? TestCatalogs.Game;
        Store = store ?? MemoryAccountStore.InMemory();
        IRegionExecutor resolvedExecutor = regionExecutor ??
            (honorRegionWorkersEnvironment
                ? ZoneSimulationSettings.RegionExecutor(ZoneSimulationSettings.RegionWorkers)
                : SequentialRegionExecutor.Instance);
        World = new ZoneWorld(
            loadTestCombat: loadTestCombat,
            expertisePenalty: expertisePenalty,
            trainerSpLearn: trainerSpLearn,
            aoi: aoi,
            game: Game,
            accounts: Store,
            clock: clock ?? (() => Now),
            spawnCatalog: spawns,
            activeMapId: map,
            geo: geo ?? Fineage.Zone.Geo.GeoEngine.Empty,
            deathRules: deathRules,
            karmaLoss: karmaLoss,
            deathDrop: deathDrop,
            deathRandom: deathRandom,
            weights: weights,
            combatRandom: combatRandom,
            serviceRandom: serviceRandom,
            spawnRandom: spawnRandom,
            dropRandom: dropRandom,
            dropCatalog: dropCatalog,
            regions: regions,
            simulationObserver: simulationObserver,
            simulationSeed: simulationSeed,
            regionExecutor: resolvedExecutor,
            bosses: bosses,
            ledgerJournal: Ledger,
            rates: rates,
            allowAmbientBoats: allowAmbientBoats,
            gameTime: gameTime,
            skillEffects: skillEffects,
            adminPolicy: adminPolicy ?? ZoneTestAdminPolicy.DefaultWorldGate,
            chatSettings: chatSettings,
            attackWireSettings: attackWireSettings,
            playerSpawnProtectionSeconds: playerSpawnProtectionSeconds
);
        World.StartEconomyPersist();
        DisposeTestOwnersAttribute.Own(this);
    }

    public void Dispose() => World.Dispose();

    /// <summary>Installs the recording <c>NetBridge</c> fake and returns it: every fanned-out packet lands there.</summary>
    public NetBridgeRecorder Record()
    {
        var (bridge, recorder) = NetBridgeRecorder.Create();
        World.NetBridge = bridge;
        return recorder;
    }

    /// <summary>One stored character row, without entering the world. Use <see cref="EnterAsync(Character)"/> to log in.</summary>
    public readonly record struct Character(string Account, int CharacterId, string Name, int ClassId);

    public Character Create(int classId = 25, int race = 1, int sex = 0, int level = 1, int x = ElfX, int y = ElfY, int z = ElfZ)
    {
        string account = "net" + (++_n);
        Assert.Equal(AddAccountStatus.Created, Store.TryAddAccount(account, "hash", "salt", 1, null));
        var kit = Game.StarterKits.Contains(classId)
            ? CharacterInventory.Rows(Game.CreateStarterInventory(classId))
            : [];
        var status = Store.TryAddCharacter(account, "Hero" + _n, classId: classId, race: race, sex: sex, out var created,
            items: kit, hairStyle: 0, hairColor: 0, face: 0, hasPosition: true, x: x, y: y, z: z,
            level: level, maxHp: 100, hp: 100, maxMp: 80, mp: 80);
        Assert.Equal(CreateCharacterStatus.Ok, status);
        return new Character(created!.Account, created.Id, created.Name, created.ClassId);
    }

    public async Task<(ZoneSession Session, ZoneEntity Entity)> EnterAsync(Character who)
    {
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, Store, World.SessionOwner, World, who.CharacterId, who.Account, who.Name, who.ClassId);
        Assert.True(await World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(World.TryGetLivePlayer(session, out var entity));
        return (session, entity);
    }

    public async Task<(ZoneSession Session, ZoneEntity Entity)> EnterAsync(
        int classId = 25, int race = 1, int sex = 0, int x = ElfX, int y = ElfY, int z = ElfZ, int level = 1) =>
        await EnterAsync(Create(classId, race, sex, level, x, y, z));
}
