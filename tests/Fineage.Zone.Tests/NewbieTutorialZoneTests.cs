using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius CT0 newbie tutorial through the zone: the Q255 events the server raises (enter world, quest timers, item
/// pickup), the four RequestTutorial* packets, Q999's gem drop and the Newbie Guide gift, read off the Net fanout.
/// </summary>
public sealed class NewbieTutorialZoneTests
{
    const int GuideNpcId = 30598, Gremlin = 18342, Gem = 6353;
    const int Soulshot = 5789, Token = 8542, Scroll = 8594;

    static QuestSaveRow Tutorial(params (string Key, string Value)[] vars) =>
        new(TutorialScript.QuestId, (int)QuestPhase.Started, vars.Select(v => new QuestSaveVar(v.Key, v.Value)).ToArray());

    [Fact]
    public async Task Newbie_guide_gives_the_kit_once_at_tutorial_ex_four_then_opens_its_chat()
    {
        var guide = Assert.Single(
            SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId).Npcs,
            row => row.NpcId == GuideNpcId);
        var bench = Village();
        BenchPlayer actor = await bench.EnterAsync("gift", "Gifted", level: 5, x: guide.X, y: guide.Y, z: guide.Z,
            quests: [Tutorial(("Ex", "4"))]);

        Assert.Null(await actor.Talk(guide.ObjectId));

        var inventory = bench.Rec.Of(FanoutInventoryUpdate).Select(c => Assert.IsType<InventoryUpdateMsg>(c[1]))
            .SelectMany(m => m.Changes).ToList();
        Assert.Contains(inventory, row => row.ItemId == Soulshot && row.Count == 200);
        Assert.Contains(inventory, row => row.ItemId == Token && row.Count == 12);
        Assert.Contains(inventory, row => row.ItemId == Scroll && row.Count == 2);
        Assert.Contains(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_026");
        Assert.Contains("SupportMagic.htm", LastHtml(bench), StringComparison.Ordinal);
        Assert.Contains(bench.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.QuestReward);
        // Hidden script state: no QuestList refresh, no quest mark.
        Assert.Empty(bench.Rec.Of("FanoutShowQuestMark"));
        int entries = bench.Ledger.Entries.Count;

        bench.Rec.Calls.Clear();
        Assert.Null(await actor.Talk(guide.ObjectId));
        Assert.Empty(bench.Rec.Of(FanoutInventoryUpdate));
        Assert.Equal(entries, bench.Ledger.Entries.Count);
        Assert.Contains("SupportMagic.htm", LastHtml(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Newbie_guide_without_the_tutorial_step_only_opens_its_chat()
    {
        var guide = Assert.Single(
            SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId).Npcs,
            row => row.NpcId == GuideNpcId);
        var bench = Village();
        BenchPlayer actor = await bench.EnterAsync("plain", "Plain", level: 5, x: guide.X, y: guide.Y, z: guide.Z,
            quests: [Tutorial()]);
        Assert.Null(await actor.Talk(guide.ObjectId));
        Assert.Empty(bench.Rec.Of(FanoutInventoryUpdate));
        Assert.Contains("SupportMagic.htm", LastHtml(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enter_world_timer_and_tutorial_links_drive_the_tutorial_window()
    {
        var bench = new WorldBench();
        BenchPlayer actor = await bench.EnterAsync("tut", "Tutee", quests: [Tutorial()]);

        bench.World.NetEnterWorldTutorial(actor.Session);
        Assert.Equal("-2", actor.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));

        // The 10 s QT timer: class voice and the welcome page (original Mobius file, links "link TE02").
        bench.World.TickQuestTimersForTest(long.MaxValue / 4);
        Assert.Contains(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_001a" && (int)c[1]! == 2);
        var page = Ui(bench, TutorialUiKind.ShowHtml);
        Assert.Contains("link TE02", page.Html, StringComparison.Ordinal);
        Assert.Equal("-3", actor.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));

        // RequestTutorialLinkHtml "TE02": page 02 and client event 1.
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialLinkHtml, "TE02", 0, CancellationToken.None));
        Assert.Equal(1, Ui(bench, TutorialUiKind.EnableClientEvent).EventId);

        // RequestTutorialClientEvent 1 / 2 / 8: the last one sends the radar to the Newbie Helper (QuestDirection, quest 0).
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 1, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 2, CancellationToken.None));
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 8, CancellationToken.None));
        var radar = Assert.IsType<QuestDirectionNetMsg>(Assert.Single(bench.Rec.Of(FanoutQuestDirection))[1]);
        Assert.Equal((0, true, -71424, 258336, -3109), (radar.QuestId, radar.Show, radar.X, radar.Y, radar.Z));

        // "close" closes the window (and is no event of the script).
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialLinkHtml, "close", 0, CancellationToken.None));
        Assert.Equal(TutorialUiKind.CloseHtml, Assert.IsType<TutorialUiNetMsg>(Assert.Single(bench.Rec.Of(FanoutTutorialUi))[1]).Kind);

        // RequestTutorialQuestionMark 1 → QM1.
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialQuestionMark, null, 1, CancellationToken.None));
        Assert.Single(bench.Rec.Of(FanoutQuestDirection));
    }

    [Fact]
    public async Task Gremlin_drops_the_blue_gem_on_the_ground_and_its_pickup_reaches_the_tutorial()
    {
        var bench = new WorldBench();
        BenchPlayer actor = await bench.EnterAsync("gem", "Gemmer", quests: [
            Tutorial(("Ex", "2")),
            new QuestSaveRow(TutorialScript.T0QuestId, (int)QuestPhase.Started, [new QuestSaveVar("step", "1")])
        ]);
        var p = actor.Player;
        var mob = bench.World.SpawnMonsterForTests(Gremlin, p.X + 20, p.Y, p.Z);
        int before = bench.World.GroundItemCountForTest();
        bench.World.QuestKillEntityForTest(p, mob);

        Assert.Equal(before + 1, bench.World.GroundItemCountForTest());
        Assert.Equal(0, actor.Inventory.CountOf(Gem));
        Assert.True(bench.World.TryGetEntityById(bench.World.FindGroundObjectIdForTest(), out var ground));
        Assert.Equal(Gem, ground.GroundItemId);

        // Mobius Npc.dropItem scatters the stack up to 70 units around the mob: stand on it to pick it up.
        actor.MoveTo(ground.X, ground.Y, ground.Z);
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryPickupAsync(actor.Session, ground.ObjectId, CancellationToken.None));
        Assert.Equal(1, actor.Inventory.CountOf(Gem));
        Assert.Equal(5, Ui(bench, TutorialUiKind.QuestionMark).EventId);
        Assert.Equal("1", p.Quests.Find(TutorialScript.QuestId)!.Get("Gemstone"));
    }

    static TutorialUiNetMsg Ui(WorldBench bench, TutorialUiKind kind) =>
        bench.Rec.Of(FanoutTutorialUi).Select(c => Assert.IsType<TutorialUiNetMsg>(c[1])).Single(m => m.Kind == kind);

    static WorldBench Village()
    {
        var village = SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId);
        return new WorldBench(
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                [SpawnCatalog.TalkingIslandVillageMapId] = village
            }),
            mapId: SpawnCatalog.TalkingIslandVillageMapId);
    }

    static string LastHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(bench.Rec.Of(nameof(FanoutNpcHtml)).Last()[1]).Html;

    const string FanoutNpcHtml = "FanoutNpcHtml";
    const string FanoutInventoryUpdate = "FanoutInventoryUpdate";
    const string FanoutTutorialUi = "FanoutTutorialUi";
    const string FanoutPlaySound = "FanoutPlaySound";
    const string FanoutQuestDirection = "FanoutQuestDirection";
}
