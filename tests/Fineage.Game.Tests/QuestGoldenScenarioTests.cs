using System.Text.Json;
using Fineage.Game.Quests;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Runs the generated golden scenarios (<c>data/quest-goldens/*.json</c>) against <see cref="QuestMachine"/>.
///
/// Each scenario was produced by executing the pinned Mobius CT0 quest script, so every expected snapshot in
/// it is the original answer, not a hand-written one. The runner only replays the player actions the scenario
/// lists (talk / bypass page / kill, with a repeat count) and asserts the engine reaches the same rows, items,
/// adena, exp and SP after every step.
///
/// A scenario whose steps the datapack cannot address (event renamed or a page the pack does not serve) is not
/// silently skipped: <c>tools/quest_golden/emit.py</c> only writes mapped scenarios, and
/// <c>QuestGoldenManifestTests</c> fails the build when a golden file has no pack row.
/// </summary>
public sealed class QuestGoldenScenarioTests
{
    static readonly GameData Data = GameData.LoadDefault();

    public static IEnumerable<object[]> Scenarios() => QuestGoldens.Files.Select(file => new object[] { file });

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Golden_replays_in_the_engine(string file)
    {
        QuestGoldens.Scenario scenario = QuestGoldens.Load(file);
        var journal = new QuestJournal();
        var inventory = new PlayerInventory(Data.Items);
        var machine = new QuestMachine(Data.Quests, Data.Items, QuestGoldens.RollOf(scenario.Draws));
        var actor = new QuestActor(scenario.Race, scenario.Level, scenario.ClassId);

        QuestGoldens.Seed(scenario.Start, journal, inventory);

        int stepIndex = 0;
        long exp = 0;
        int sp = 0;
        foreach (QuestGoldens.Step step in scenario.Steps)
        {
            for (int repeat = 0; repeat < step.Repeat; repeat++)
            {
                QuestOutcome outcome = step.Kind switch
                {
                    "talk" => machine.Talk(journal, inventory, scenario.QuestId, step.NpcId, actor),
                    "adv_event" => machine.AdvEvent(journal, inventory, scenario.QuestId, step.NpcId, step.Event, actor),
                    "kill" => Kill(machine, journal, inventory, step.NpcId, actor),
                    "first_talk" => machine.FirstTalk(journal, inventory, step.NpcId, "", actor),
                    _ => throw new InvalidOperationException(
                        $"Quest {scenario.QuestId} scenario {file} step {stepIndex} has unknown kind '{step.Kind}'.")
                };

                Assert.True(outcome.Ok,
                    $"Quest {scenario.QuestId} scenario {file} step {stepIndex} ({step.Kind} npc {step.NpcId}" +
                    $"{(step.Event.Length > 0 ? $" event {step.Event}" : "")}) refused: {outcome.Failure} {outcome.Message}");
                exp += outcome.Exp;
                sp += outcome.Sp;
            }

            AssertSnapshot(scenario.QuestId, file, stepIndex, step.Expect, journal, inventory, exp, sp);
            stepIndex++;
        }

        AssertSnapshot(scenario.QuestId, file, -1, scenario.Final, journal, inventory, exp, sp);
    }

    /// <summary>
    /// One monster death, credited exactly the way the zone credits it (<c>ZoneWorldQuests</c>):
    /// <see cref="QuestMachine.OnKill"/> for the plain steps, then <see cref="QuestMachine.OnPartyKill"/> for the
    /// steps Mobius gates with <c>getRandomPartyMember</c>. The golden player is alone, so the only party candidate
    /// is the killer itself — which is also what Mobius does for a solo player.
    ///
    /// The two calls are disjoint: <c>OnKill</c> skips <c>party: true</c> rows, so a quest that writes
    /// <c>getRandomPartyMember</c> drops is credited once, by the second call.
    /// </summary>
    static QuestOutcome Kill(QuestMachine machine, QuestJournal journal, PlayerInventory inventory, int npcId,
        QuestActor actor)
    {
        var outcome = machine.OnKill(journal, inventory, npcId, actor);
        if (!outcome.Ok)
            return outcome;
        long exp = outcome.Exp;
        int sp = outcome.Sp;
        foreach (int questId in machine.PartyKillQuests(npcId))
        {
            if (!machine.PartyKillApplies(journal, inventory, questId, npcId, actor))
                continue;
            var party = machine.OnPartyKill(journal, inventory, questId, npcId, actor);
            if (!party.Ok)
                return party;
            exp += party.Exp;
            sp += party.Sp;
        }

        return new QuestOutcome
        {
            Html = outcome.Html,
            QuestId = outcome.QuestId,
            Hook = outcome.Hook,
            JournalChanged = outcome.JournalChanged,
            Sounds = outcome.Sounds,
            Lines = outcome.Lines,
            Items = outcome.Items,
            Spawns = outcome.Spawns,
            SpawnsAt = outcome.SpawnsAt,
            Extras = outcome.Extras,
            Noble = outcome.Noble,
            Teleport = outcome.Teleport,
            Social = outcome.Social,
            Exp = exp,
            Sp = sp
        };
    }

    static void AssertSnapshot(int questId, string file, int step, QuestGoldens.Snapshot expected,
        QuestJournal journal, PlayerInventory inventory, long exp, int sp)
    {
        string where = step < 0
            ? $"Quest {questId} scenario {file} final state"
            : $"Quest {questId} scenario {file} step {step}";

        // Rows: the Mobius script's own rows, including rows of other quests it read (prerequisites).
        foreach (var (rowId, row) in expected.Rows)
        {
            QuestProgress? actual = journal.Find(rowId);
            if (row.State < 0)
            {
                Assert.Null(actual);
                continue;
            }

            // Mobius allocates the CREATED row lazily inside onTalk (getQuestState(player, true)); an untouched
            // CREATED row carries no progress. The datapack spells that state as "no row at all" (every intro
            // page is `when: absent`), so both are the same answer here. Anything the script actually stored
            // (a var, a cond, a transition) must still match below.
            if (row.State == (int)QuestPhase.Created && row.Vars.Count == 0)
            {
                if (actual != null)
                {
                    Assert.Equal(QuestPhase.Created, actual.Phase);
                    Assert.Empty(actual.Vars);
                }

                continue;
            }

            Assert.NotNull(actual);
            Assert.True((QuestPhase)row.State == actual!.Phase,
                $"{where}: quest {rowId} phase is Mobius {row.State}, engine {(int)actual.Phase}.");
            if (row.State == (int)QuestPhase.Completed)
                continue;
            Assert.True(row.Cond == actual.Cond,
                $"{where}: quest {rowId} cond is Mobius {row.Cond}, engine {actual.Cond}.");
            foreach (var (key, value) in row.Vars)
                Assert.True(value == actual.Get(key),
                    $"{where}: quest {rowId} var {key} is Mobius '{value}', engine '{actual.Get(key)}'.");
            Assert.True(row.Vars.Count == actual.Vars.Count,
                $"{where}: quest {rowId} has {actual.Vars.Count} vars, Mobius {row.Vars.Count} " +
                $"(engine: {string.Join(",", actual.Vars.Keys.OrderBy(k => k, StringComparer.Ordinal))}; " +
                $"Mobius: {string.Join(",", row.Vars.Keys.OrderBy(k => k, StringComparer.Ordinal))}).");
        }

        // Bag: every held item id and count, the same view Mobius getQuestItemsCount reports. Adena is the
        // cash column, asserted separately below (Mobius keeps it out of the quest-item bag).
        var held = new Dictionary<int, int>();
        foreach (var item in inventory.Items)
        {
            if (item.Count <= 0 || item.ItemId == QuestCatalog.AdenaItemId)
                continue;
            held[item.ItemId] = held.GetValueOrDefault(item.ItemId) + item.Count;
        }

        foreach (var (itemId, count) in expected.Items)
            Assert.True(count == held.GetValueOrDefault(itemId),
                $"{where}: item {itemId} is Mobius x{count}, engine x{held.GetValueOrDefault(itemId)}.");

        foreach (var (itemId, count) in held)
            if (!expected.Items.ContainsKey(itemId))
                Assert.Fail($"{where}: engine holds item {itemId} x{count} that the Mobius script does not give.");

        Assert.True(expected.Adena == inventory.CountOf(QuestCatalog.AdenaItemId),
            $"{where}: adena is Mobius {expected.Adena}, engine {inventory.CountOf(QuestCatalog.AdenaItemId)}.");

        // exp/SP: the engine returns them on the outcome (the caller applies them to the character), so the runner
        // sums them and compares the total here.
        Assert.True(expected.Exp == exp && expected.Sp == sp,
            $"{where}: Mobius awards exp {expected.Exp} / sp {expected.Sp}, engine awarded exp {exp} / sp {sp}.");
    }
}

/// <summary>The golden catalogue on disk and its manifest, resolved from the test output directory upward.</summary>
public static class QuestGoldens
{
    public sealed record Row(int State, int Cond, IReadOnlyDictionary<string, string> Vars);

    public sealed record Snapshot(
        IReadOnlyDictionary<int, Row> Rows,
        IReadOnlyDictionary<int, int> Items,
        long Adena,
        long Exp,
        int Sp);

    public sealed record Step(string Kind, int NpcId, string Event, int Repeat, Snapshot Expect);

    public sealed record Scenario(
        int QuestId,
        string Draws,
        int Race,
        int Level,
        int ClassId,
        Snapshot Start,
        IReadOnlyList<Step> Steps,
        Snapshot Final);

    public static string Directory { get; } = FindDirectory();

    public static IReadOnlyList<string> Files { get; } =
        System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.GetFiles(Directory, "*.json")
                .Where(static f => char.IsAsciiDigit(Path.GetFileName(f)[0]))
                .OrderBy(static f => f, StringComparer.Ordinal)
                .ToArray()
            : [];

    static string FindDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "data", "quest-goldens");
            if (System.IO.Directory.Exists(candidate))
                return candidate;
        }

        return Path.Combine(AppContext.BaseDirectory, "data", "quest-goldens");
    }

    public static Scenario Load(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;
        var player = root.GetProperty("player");
        return new Scenario(
            root.GetProperty("questId").GetInt32(),
            root.GetProperty("draws").GetString() ?? "always",
            RaceId(player.GetProperty("race").GetString() ?? ""),
            player.GetProperty("level").GetInt32(),
            player.GetProperty("classId").GetInt32(),
            ReadSnapshot(root.GetProperty("start")),
            root.GetProperty("steps").EnumerateArray().Select(ReadStep).ToArray(),
            ReadSnapshot(root.GetProperty("final")));
    }

    /// <summary>Mobius <c>Rnd.nextDouble</c> stream: "always" rolls 0 (every chance gate passes), "never" 0.999999.</summary>
    public static Func<double> RollOf(string draws) => draws switch
    {
        "always" => static () => 0.0,
        "never" => static () => 0.999999,
        _ => throw new InvalidOperationException($"Unknown golden draw mode '{draws}'.")
    };

    public static void Seed(Snapshot start, QuestJournal journal, PlayerInventory inventory)
    {
        foreach (var (itemId, count) in start.Items)
            inventory.Add(itemId, count);
        // Adena is the cash column of the same snapshot: a quest whose precondition is "you already have 500 000
        // adena" (Q33's shoe order) cannot be walked or replayed from an empty purse.
        if (start.Adena > 0)
            inventory.Add(QuestCatalog.AdenaItemId, (int)Math.Min(start.Adena, int.MaxValue));
        foreach (var (rowId, row) in start.Rows)
        {
            // Mobius materializes an empty CREATED row the first time a script calls getQuestState(player, true);
            // it is not part of the starting state. The datapack spells "no progress yet" as no row at all and
            // its intro pages are `when: absent`, so seeding the CREATED row would block the first talk.
            if (row.State == (int)QuestPhase.Created && row.Vars.Count == 0)
                continue;
            var progress = journal.Add(rowId, (QuestPhase)row.State);
            progress.Replace((QuestPhase)row.State, row.Vars);
        }
    }

    static Step ReadStep(JsonElement element)
    {
        string kind = element.GetProperty("kind").GetString() ?? "";
        return new Step(
            kind,
            element.GetProperty("npcId").GetInt32(),
            element.TryGetProperty("event", out var evt) ? evt.GetString() ?? "" : "",
            element.TryGetProperty("repeat", out var repeat) ? repeat.GetInt32() : 1,
            ReadSnapshot(element.GetProperty("expect")));
    }

    static Snapshot ReadSnapshot(JsonElement element)
    {
        var rows = new Dictionary<int, Row>();
        foreach (var property in element.GetProperty("rows").EnumerateObject())
        {
            var row = property.Value;
            var vars = new Dictionary<string, string>(StringComparer.Ordinal);
            if (row.TryGetProperty("vars", out var varsElement))
            {
                foreach (var pair in varsElement.EnumerateObject())
                    vars[pair.Name] = pair.Value.GetString() ?? "";
            }

            rows[int.Parse(property.Name)] = new Row(
                row.GetProperty("state").GetInt32(),
                row.GetProperty("cond").GetInt32(),
                vars);
        }

        var items = new Dictionary<int, int>();
        foreach (var property in element.GetProperty("items").EnumerateObject())
            items[int.Parse(property.Name)] = property.Value.GetInt32();

        return new Snapshot(
            rows,
            items,
            element.GetProperty("adena").GetInt64(),
            element.GetProperty("exp").GetInt64(),
            element.GetProperty("sp").GetInt32());
    }

    static int RaceId(string race) => race switch
    {
        "HUMAN" => 0,
        "ELF" => 1,
        "DARK_ELF" => 2,
        "ORC" => 3,
        "DWARF" => 4,
        _ => throw new InvalidOperationException($"Unknown golden race '{race}'.")
    };
}
