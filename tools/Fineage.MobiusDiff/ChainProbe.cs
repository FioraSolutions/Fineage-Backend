using System.Globalization;
using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Npcs;
using Fineage.Zone.Siege;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;

namespace Fineage.MobiusDiff;

/// <summary>
/// Production-side chain driver. It builds a normal <see cref="ZoneWorld"/>, enters the scene's characters and runs
/// each step through the same entry the Net packet handler calls. Observations are the same names the golden uses, so
/// a chain asserts the world's state, the player's bag, the line the player saw and the refusal the journal recorded.
/// </summary>
public static class ChainProbe
{
    public const string MapId = "chain_scene";
    public const long FixedStartUnixMs = 1_800_000_000_000;

    public static async Task<IReadOnlyList<ChainDiffRow>> RunAsync(
        ChainScene scene,
        GameData game,
        NpcCatalog npcs,
        CancellationToken cancellationToken = default)
    {
        var rows = new List<ChainDiffRow>();
        var store = MemoryAccountStore.InMemory();
        var recorder = new ChainRecorder();
        DateTimeOffset start = string.IsNullOrWhiteSpace(scene.StartAt)
            ? DateTimeOffset.FromUnixTimeMilliseconds(FixedStartUnixMs)
            : DateTimeOffset.Parse(scene.StartAt, CultureInfo.InvariantCulture);
        var worlds = new ProgressionWorld(game, store, scene.Seed, recorder, start);

        var players = new Dictionary<string, ZoneSession>(StringComparer.Ordinal);
        var entities = new Dictionary<string, ZoneEntity>(StringComparer.Ordinal);
        int n = 0;
        foreach (var actor in scene.Actors)
        {
            n++;
            string account = "chain" + n.ToString(CultureInfo.InvariantCulture);
            if (store.TryAddAccount(account, "hash", "salt", 1, null) != AddAccountStatus.Created)
                throw new InvalidOperationException($"{scene.Id}: could not create account '{account}'.");
            string name = "Chain" + n.ToString(CultureInfo.InvariantCulture);
            var bag = actor.Items.Count > 0
                ? actor.Items.Select(i => new StoredItem(i.ItemId, (int)i.Count, i.Enchant)).ToArray()
                : game.StarterKits.Contains(actor.ClassId)
                    ? CharacterInventory.Rows(game.CreateStarterInventory(actor.ClassId))
                    : [];
            var status = store.TryAddCharacter(
                account, name, actor.ClassId, actor.Race, sex: 0, out var character, items: bag,
                hasPosition: true, x: 46045, y: 41251, z: -3440, level: Math.Max(1, actor.Level));
            if (status != CreateCharacterStatus.Ok || character == null)
                throw new InvalidOperationException(
                    $"{scene.Id}: could not create actor '{actor.Key}' ({status}).");
            AccountSessionFence fence = AcquireSessionLease(store, account, character.Id, worlds.World);
            if (actor.Sp > 0)
                store.TrySaveProgress(account, character.Id, fence, actor.Level, character.Exp, actor.Sp,
                    character.MaxHp, character.Hp, character.MaxMp, character.Mp, character.MaxCp, character.Cp);
            if (actor.LearnedSkills.Count > 0)
            {
                store.TryReplaceLearnedSkills(account, character.Id, fence, actor.LearnedSkills.Select(p => new StoredSkill(int.Parse(p.Key, CultureInfo.InvariantCulture), p.Value)).ToList());
            }
            if (actor.KnownRecipes.Count > 0)
                store.TryReplaceKnownRecipes(account, character.Id, fence, actor.KnownRecipes);
            if (actor.Quests.Count > 0)
            {
                store.TryReplaceQuests(account, character.Id, fence, actor.Quests.Select(q => new QuestSaveRow(
                        int.Parse(q.Key, CultureInfo.InvariantCulture),
                        (int)QuestPhase.Started,
                        [new QuestSaveVar("cond", q.Value.ToString(CultureInfo.InvariantCulture))])).ToList());
            }
            if (actor.Subclass is { } sub)
            {
                store.TrySaveClassState(account, character.Id, fence, new CharacterClassState
                {
                    BaseClassId = actor.ClassId,
                    ClassIndex = 0,
                    Noble = actor.Noble,
                    Slots = [new StoredClassSlot { Index = sub.Index, ClassId = sub.ClassId, Level = sub.Level, Sp = sub.Sp }]
                });
            }
            if (actor.Noble)
                // The Olympiad board is the noblesse source of truth: the enter path reads it back onto the entity.
                worlds.World.GrantNoblesse(character.Id);

            var session = new ZoneSession();
            session.BindAuth(character.Id, account, name, character.ClassId, fence, actor.Race);
            // Mobius chains enter without NetZoneServer; mirror zone auth BeginLife before TryEnterAsync.
            worlds.World.BeginEntityWireLife(character.Id);
            if (!await worlds.EnterAsync(session, cancellationToken))
                throw new InvalidOperationException($"{scene.Id}: actor '{actor.Key}' could not enter the world.");
            if (!worlds.World.TryGetLivePlayer(session, out var live))
                throw new InvalidOperationException($"{scene.Id}: actor '{actor.Key}' is not live after enter.");
            players[actor.Key] = session;
            entities[actor.Key] = live;
        }

        foreach (var step in scene.Steps)
            rows.AddRange(await RunStepAsync(scene, worlds, step, players, entities, recorder, store, cancellationToken));

        return rows;
    }

    internal static AccountSessionFence AcquireSessionLease(
        MemoryAccountStore store,
        string account,
        int characterId,
        ZoneWorld world)
    {
        AccountSessionLeaseAcquireStatus status = store.TryAcquireAccountSessionLease(
            account,
            characterId,
            world.SessionOwner,
            Guid.NewGuid(),
            AccountSessionLeaseCaptureMode.Exclusive,
            out AccountSessionFence fence);
        if (status != AccountSessionLeaseAcquireStatus.Acquired)
            throw new InvalidOperationException(
                $"could not acquire session lease account={account} character={characterId} zone={world.SessionOwner}: {status}");
        return fence;
    }

    static async Task<IReadOnlyList<ChainDiffRow>> RunStepAsync(
        ChainScene scene,
        ProgressionWorld worlds,
        ChainStep step,
        Dictionary<string, ZoneSession> players,
        Dictionary<string, ZoneEntity> entities,
        ChainRecorder recorder,
        MemoryAccountStore store,
        CancellationToken ct)
    {
        var rows = new List<ChainDiffRow>();
        if (!players.TryGetValue(step.Actor, out var session))
            throw new InvalidDataException($"{scene.Id}/{step.Key}: unknown actor '{step.Actor}'.");

        recorder.Clear();
        worlds.World.ClearRefusals();
        string? code = await ExecuteAsync(scene, worlds, step, session, players, entities, ct);

        rows.Add(Row(step.Key, "code", step.ExpectCode ?? "<null>", code ?? "<null>", code == step.ExpectCode));

        int lineId = recorder.LastSystemMessageId;
        rows.Add(Row(step.Key, "line", step.ExpectLine.ToString(CultureInfo.InvariantCulture),
            lineId.ToString(CultureInfo.InvariantCulture), lineId == step.ExpectLine));

        if (step.ExpectCode is { } refusalCode and not "bad_request")
        {
            var refusal = worlds.World.Refusals.LastOrDefault();
            rows.Add(Row(step.Key, "refusal",
                step.ExpectRefusal ?? refusalCode,
                refusal?.Code ?? "<none>",
                string.Equals(refusal?.Code, step.ExpectRefusal ?? refusalCode, StringComparison.Ordinal)));
            // A refusal that reached the player must also reach the log with the same code (no silent refusal).
            rows.Add(Row(step.Key, "refusal-logged", "true",
                (refusal != null).ToString().ToLowerInvariant(), refusal != null));
        }
        else
        {
            var refusal = worlds.World.Refusals.LastOrDefault();
            // A success step must not leave a refusal behind; that would mean the code refused and still said it worked.
            bool unexpected = refusal != null && refusal.Action == step.Action;
            rows.Add(Row(step.Key, "unexpected-refusal", "<none>", refusal?.Code ?? "<none>", !unexpected));
        }

        foreach (var (name, expected) in step.Expect)
            rows.Add(Row(step.Key, name, expected, Observe(worlds, session, entities[step.Actor], name), Observe(worlds, session, entities[step.Actor], name) == expected));

        return rows;
    }

    static ChainDiffRow Row(string step, string check, string expected, string actual, bool pass) =>
        new() { Step = step, Check = check, Expected = expected, Actual = actual, Pass = pass };

    static string Observe(ProgressionWorld worlds, ZoneSession session, ZoneEntity entity, string name)
    {
        var inventory = entity.Inventory;
        return name switch
        {
            "adena" => (inventory?.CountOf(57) ?? 0).ToString(CultureInfo.InvariantCulture),
            "mp" => entity.CurMp.ToString(CultureInfo.InvariantCulture),
            "maxmp" => entity.MaxMp.ToString(CultureInfo.InvariantCulture),
            "sp" => entity.Sp.ToString(CultureInfo.InvariantCulture),
            "level" => entity.Level.ToString(CultureInfo.InvariantCulture),
            "class" => entity.ClassId.ToString(CultureInfo.InvariantCulture),
            "noble" => entity.Noble.ToString().ToLowerInvariant(),
            "hero" => entity.Hero.ToString().ToLowerInvariant(),
            "subclasses" => string.Join(",", worlds.World.SubclassesOf(entity).Select(s => s.ClassId)),
            "skills" => string.Join(",", entity.LearnedSkills.Keys.Order()),
            "recipes" => string.Join(",", entity.KnownRecipes.Order()),
            "world" => worlds.Describe(),
            _ when name.StartsWith("count:", StringComparison.Ordinal) =>
                // count:45 = how many of item 45 the character carries after the step.
                (inventory?.CountOf(int.Parse(name.AsSpan(6), CultureInfo.InvariantCulture)) ?? 0)
                    .ToString(CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException($"chain scene: unknown observation '{name}'")
        };
    }

    static async Task<string?> ExecuteAsync(
        ChainScene scene,
        ProgressionWorld worlds,
        ChainStep step,
        ZoneSession session,
        Dictionary<string, ZoneSession> players,
        Dictionary<string, ZoneEntity> entities,
        CancellationToken ct)
    {
        var args = step.Args;
        string Arg(string key) => args.TryGetValue(key, out var value) ? value : "";
        int Int(string key) => args.TryGetValue(key, out var raw) && raw.Length > 0
            ? int.Parse(raw, CultureInfo.InvariantCulture)
            : 0;
        ZoneEntity Actor(string key) => entities[key];

        switch (step.Action)
        {
            case "learn-skill":
                // Mobius RequestAcquireSkill at a trainer: SP is taken, the skill enters the book, the list refreshes.
                return worlds.World.TrainerService(session, NpcServiceIntent.LearnSkill, Int("skillId"));

            case "bypass":
                {
                    // A subclass / noblesse / festival page: the same path the bypass packet takes. The service id is
                    // the page number the client sends next to the intent; the arg is its trailing text.
                    int serviceId = args.ContainsKey("serviceId") ? Int("serviceId") : 0;
                    var npc = new ZoneEntity
                    {
                        Kind = ZoneEntityKind.Npc,
                        NpcId = Int("npcId"),
                        Name = Arg("name") is { Length: > 0 } name ? name : "Master",
                        ObjectId = 0,
                        NpcType = Arg("npcType") is { Length: > 0 } type ? type : "VillageMasterFighter"
                    };
                    return worlds.World.ApplyNpcService(session, npc, Arg("intent"), serviceId, Arg("arg"));
                }

            case "village-master":
                // Mobius village_master scripts (Quest FirstClassTransferTalk / *Change1 / *Change2) as data.
                return worlds.World.VillageMaster(session, Int("npcId"), Arg("script"), Arg("evt"));

            case "quest-event":
                {
                    // Mobius Quest.onTalk / onEvent at an NPC: the same entry the talk packet and a bypass reach.
                    int npcObjectId = worlds.World.SpawnFolkNpc(Int("npcId"), entities[step.Actor].X + 20,
                        entities[step.Actor].Y, entities[step.Actor].Z).ObjectId;
                    return await worlds.World.TryQuestEventAsync(session, npcObjectId, Int("questId"), Arg("event"), ct);
                }

            case "subclass-activate":
                return worlds.World.ActivateSubclass(session, Int("index")) ? null : "subclass_activate";

            case "crystallize":
                {
                    // The object id is not stable across a run: the scene names the item it means, and the probe
                    // resolves the live stack, exactly as the packet's object id would point at that stack.
                    int objectId = args.ContainsKey("objectId")
                        ? Int("objectId")
                        : (entities[step.Actor].Inventory?.FindByItemId(Int("itemId"))?.ObjectId ?? 0);
                    return await worlds.World.TryCrystallizeItemAsync(session, objectId, Int("count"), ct);
                }

            case "recipe-make":
                return await worlds.World.TryRecipeMakeSelfAsync(
                    session, new RecipeMakeSelfMsg { RecipeId = Int("recipeId") }, ct);

            case "manor":
                return await worlds.World.TryManorCommandAsync(session, new ManorCommandNetMsg
                {
                    Kind = Int("kind"),
                    CastleId = Int("castleId"),
                    NpcObjectId = Int("npcObjectId"),
                    Next = Arg("next") == "true",
                    Rows = ManorRows(args)
                }, ct);

            case "seven-signs":
                return await worlds.World.TrySevenSignsActionAsync(session, new SevenSignsActionRequestMsg
                {
                    Action = Int("action"),
                    Cabal = Int("cabal"),
                    Seal = Int("seal"),
                    BlueStones = Int("blue"),
                    GreenStones = Int("green"),
                    RedStones = Int("red")
                }, ct);

            case "seven-signs-advance":
                await worlds.World.AdvanceSevenSignsAsync(ct);
                return null;

            case "lottery":
                return worlds.World.Loto(session, Int("value"), Int("npcId"));

            case "olympiad-status":
                return await worlds.World.TryOlympiadStatusAsync(session, ct);

            case "olympiad-register":
                return await worlds.World.TryOlympiadRegisterAsync(session, new OlympiadRegisterRequestMsg
                {
                    Classed = Int("classed")
                }, ct);

            case "olympiad-unregister":
                return await worlds.World.TryOlympiadUnregisterAsync(session, ct);

            case "olympiad-result":
                return worlds.World.ReportOlympiadResult(Int("matchId"), Int("winner"));

            case "noble":
                return worlds.World.TrySetNoble(Actor(Arg("target")).ObjectId, bool.Parse(Arg("on"))) ? null : "world";

            case "raid-points":
                // Mobius RaidBossPointsManager: the killer's contribution is recorded on the boss death row.
                worlds.World.NoteRaidBossPointsOnStep(Actor(Arg("boss")), Actor(step.Actor));
                return null;

            case "siege-start":
                return worlds.World.StartSiege(Int("castleId")) == SiegeStartKind.Started ? null : "siege_not_started";

            case "tick":
                // Advance the world clock the scene pinned, then run the due actors (siege, olympiad, lottery, manor).
                worlds.Advance(TimeSpan.FromSeconds(Int("seconds")));
                return null;

            default:
                throw new InvalidDataException(
                    $"{scene.Id}/{step.Key}: action '{step.Action}' is not wired in the chain probe");
        }
    }

    static ManorRowNet[] ManorRows(Dictionary<string, string> args)
    {
        // Rows arrive as row0=itemId:count, row1=itemId:count, so a chain keeps the order it wrote.
        var rows = new List<ManorRowNet>();
        for (int i = 0; args.TryGetValue("row" + i.ToString(CultureInfo.InvariantCulture), out var text); i++)
        {
            var parts = text.Split(':');
            rows.Add(new ManorRowNet
            {
                ItemId = int.Parse(parts[0], CultureInfo.InvariantCulture),
                Count = long.Parse(parts[1], CultureInfo.InvariantCulture)
            });
        }

        return rows.ToArray();
    }

    /// <summary>Records what the player was shown, so a chain can assert the line id and not only the code.</summary>
    internal sealed class ChainRecorder
    {
        public int LastSystemMessageId { get; private set; }

        /// <summary>The line the chain observes; a crystallize step shows the item line before the earned line.</summary>
        public int FirstSystemMessageId { get; private set; }

        public void Clear()
        {
            LastSystemMessageId = 0;
            FirstSystemMessageId = 0;
        }

        public void SystemMessage(int id)
        {
            if (FirstSystemMessageId == 0)
                FirstSystemMessageId = id;
            LastSystemMessageId = id;
        }
    }

    /// <summary>A world plus the small, production-shaped helpers a chain needs to describe its outcome.</summary>
    internal sealed class ProgressionWorld
    {
        public ZoneWorld World { get; }

        readonly ChainRecorder _recorder;
        string _last = "";
        DateTimeOffset _now = DateTimeOffset.FromUnixTimeMilliseconds(FixedStartUnixMs);

        public ProgressionWorld(GameData game, MemoryAccountStore store, int seed, ChainRecorder recorder,
            DateTimeOffset? start = null)
        {
            _recorder = recorder;
            if (start.HasValue)
                _now = start.Value;
            IRegionExecutor executor = SequentialRegionExecutor.Instance;
            World = new ZoneWorld(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                game: game,
                accounts: store,
                ledgerJournal: new MemoryLedgerJournal(),
                aoi: new GridAoi(3000),
                geo: GeoEngine.Empty,
                clock: () => _now,
                spawnRandom: new Random(seed),
                dropRandom: new Random(seed + 1),
                combatRandom: new Random(seed + 2),
                regionExecutor: executor,
                includeEnabledMaps: false,
                allowAmbientBoats: false
, adminPolicy: MobiusDiffAdminPolicy.DefaultWorldGate);
            World.StartEconomyPersist();
            var bridge = DispatchProxy.Create<IWorldEventPublisher, ChainBridge>();
            ((ChainBridge)(object)bridge).Attach(recorder);
            World.NetBridge = bridge;
        }

        public Task<bool> EnterAsync(ZoneSession session, CancellationToken ct) => World.TryEnterAsync(session, ct);

        /// <summary>Moves the pinned wall clock and lets every deadline actor see the new time.</summary>
        public void Advance(TimeSpan by)
        {
            _now += by;
            World.AdvanceLottery();
            World.AdvanceManor();
            World.AdvanceMammon();
            World.AdvanceSieges();
        }

        public string Describe() => _last;

        internal void NoteLine(int id)
        {
            _recorder.SystemMessage(id);
            _last = id.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Records every <see cref="IWorldEventPublisher"/> call the world makes; the system-message call is also fed to
    /// <see cref="ChainRecorder"/>, so a chain asserts the line the player saw. Nothing here changes gameplay.
    /// </summary>
    class ChainBridge : DispatchProxy
    {
        ChainRecorder _recorder = null!;

        public void Attach(ChainRecorder recorder) => _recorder = recorder;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method == null)
                return null;
            args ??= [];

            // Prepare* returns the deferred half of the matching Fanout*; run it so the Fanout branch records once.
            if (method.ReturnType == typeof(PreparedFanout))
            {
                string sent = "Fanout" + method.Name["Prepare".Length..];
                object?[] captured = args;
                return new PreparedFanout(() => Record(sent, captured), [(int)captured[0]!]);
            }

            if (method.ReturnType == typeof(Action))
            {
                object?[] captured = args;
                return (Action)(() => Record(method.Name, captured));
            }

            Record(method.Name, args);
            return method.ReturnType == typeof(bool) ? false : null;
        }

        void Record(string name, object?[] args)
        {
            if (name == nameof(IWorldEventPublisher.FanoutSystemMessage) && args.Length == 2
                && args[1] is SystemMessageMsg message)
            {
                _recorder.SystemMessage(message.Id);
            }
        }
    }
}
