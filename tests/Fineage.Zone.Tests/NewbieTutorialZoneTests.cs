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
    public async Task Newbie_helper_first_talk_removes_CE8_radar_without_clearing_a_different_pin()
    {
        const int HelperNpcId = 30009;
        var helper = Assert.Single(
            SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId).Npcs,
            row => row.NpcId == HelperNpcId);
        var bench = Village();
        BenchPlayer actor = await bench.EnterAsync("radarclr", "Radar", quests: [Tutorial()]);

        bench.World.NetEnterWorldTutorial(actor.Session);
        bench.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialLinkHtml, "TE02", 0, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 1, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 2, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 8, CancellationToken.None));
        const int ce8X = -71424, ce8Y = 258336, ce8Z = -3109;
        var ce8 = Assert.IsType<QuestDirectionNetMsg>(Assert.Single(bench.Rec.Of(FanoutQuestDirection))[1]);
        Assert.Equal((0, true, ce8X, ce8Y, ce8Z), (ce8.QuestId, ce8.Show, ce8.X, ce8.Y, ce8.Z));

        bench.Rec.Calls.Clear();
        Assert.Null(bench.World.NpcScriptBypass(actor.Session, 31775, "RaidbossInfo", "25001"));
        int bossX = Assert.IsType<QuestDirectionNetMsg>(Assert.Single(bench.Rec.Of(FanoutQuestDirection))[1]).X;
        Assert.NotEqual(ce8X, bossX);

        bench.Rec.Calls.Clear();
        actor.MoveTo(helper.X, helper.Y, helper.Z);
        Assert.Null(await actor.Talk(helper.ObjectId));
        var removed = Assert.IsType<QuestDirectionNetMsg>(Assert.Single(bench.Rec.Of(FanoutQuestDirection))[1]);
        Assert.Equal((0, false, ce8X, ce8Y, ce8Z), (removed.QuestId, removed.Show, removed.X, removed.Y, removed.Z));
        Assert.DoesNotContain(bench.Rec.Of(FanoutQuestDirection), c =>
        {
            var m = Assert.IsType<QuestDirectionNetMsg>(c[1]);
            return !m.Show && m.X == bossX;
        });
    }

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

        var cleared = Assert.IsType<QuestDirectionNetMsg>(
            bench.Rec.Of(FanoutQuestDirection).Select(c => c[1]).OfType<QuestDirectionNetMsg>().Single(m => !m.Show));
        Assert.Equal((0, false, -84058, 243239, -3730), (cleared.QuestId, cleared.Show, cleared.X, cleared.Y, cleared.Z));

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
    public async Task First_enter_sets_uc_memo_to_one_so_relog_does_not_replay_welcome_QT()
    {
        // First enter sets ucMemo=1 immediately so the welcome dialog does not replay on every relog.
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer first = await bench.EnterAsync("greetonce", "Greeter", quests: [Tutorial()]);
        await RunWelcomeThroughPageTwoAsync(bench, first);

        await bench.World.LeaveAsync(first.Session, CancellationToken.None);
        Assert.Equal("1", first.SavedRecord().Quests!.Single(q => q.QuestId == TutorialScript.QuestId).Vars!
            .Single(v => v.Key == "ucMemo").Value);

        bench.Rec.Calls.Clear();
        BenchPlayer relog = await bench.EnterAsync("greetonce", "Greeter", clearRecorder: false);
        bench.World.NetEnterWorldTutorial(relog.Session);
        bench.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.DoesNotContain(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_001a");
    }

    [Fact]
    public async Task RequestTutorialClientEvent_8_persists_uc_memo_and_relog_skips_welcome_QT_arm()
    {
        // Mobius RequestTutorialClientEvent (retail 0x7E) → CE8 → ucMemo=1; UC switch no longer arms QT on enter.
        // Net: NetOpcode.RequestTutorialClientEvent 0x03FF, int event id 8 → TutorialScript.ClientEvent(8) → CE8 row.
        // Same zone id for both worlds: restart clears the crashed lease row; a parallel test must not change FINEAGE_ZONE_ID mid-test.
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, zoneId: zoneId);
        BenchPlayer first = await bench.EnterAsync("ce8persist", "CeEighter", quests: [Tutorial()]);
        await RunWelcomeThroughPageTwoAsync(bench, first);
        Assert.Null(await bench.World.TryTutorialRequestAsync(first.Session, NetOpcode.RequestTutorialClientEvent, null, 8, CancellationToken.None));
        Assert.Equal("1", first.Player.Quests.Find(TutorialScript.QuestId)!.Get("ucMemo"));
        Assert.Equal("tutorial_voice_007", Assert.Single(bench.Rec.Of(FanoutPlaySound).Select(c => (string)c[2]!),
            v => v == "tutorial_voice_007"));

        await bench.World.LeaveAsync(first.Session, CancellationToken.None);
        Assert.Equal("1", first.SavedRecord().Quests!.Single(q => q.QuestId == TutorialScript.QuestId).Vars!
            .Single(v => v.Key == "ucMemo").Value);

        bench.Rec.Calls.Clear();
        BenchPlayer relog = await bench.EnterAsync("ce8persist", "CeEighter", clearRecorder: false);
        bench.World.NetEnterWorldTutorial(relog.Session);
        bench.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.Equal("1", relog.Player.Quests.Find(TutorialScript.QuestId)!.Get("ucMemo"));
        Assert.DoesNotContain(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_001a");

        var restarted = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: bench.Store, zoneId: zoneId);
        BenchPlayer afterRestart = await restarted.EnterAsync("ce8persist", "CeEighter", clearRecorder: false);
        restarted.World.NetEnterWorldTutorial(afterRestart.Session);
        restarted.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.DoesNotContain(restarted.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_001a");
    }

    static async Task RunWelcomeThroughPageTwoAsync(WorldBench bench, BenchPlayer actor)
    {
        bench.World.NetEnterWorldTutorial(actor.Session);
        bench.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialLinkHtml, "TE02", 0, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 1, CancellationToken.None));
        Assert.Null(await bench.World.TryTutorialRequestAsync(actor.Session, NetOpcode.RequestTutorialClientEvent, null, 2, CancellationToken.None));
        bench.Rec.Calls.Clear();
    }

    [Fact]
    public async Task Enter_world_timer_and_tutorial_links_drive_the_tutorial_window()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("tut", "Tutee", quests: [Tutorial()]);

        bench.World.NetEnterWorldTutorial(actor.Session);
        Assert.Equal("-2", actor.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));

        // The 10 s QT timer: class voice and the welcome page (original Mobius file; its `link TE02` anchor ships as
        // `TE02` because the retail client strips the `link` verb and Fineage sends the action verbatim).
        bench.World.AdvanceQuestTimers(long.MaxValue / 4);
        Assert.Contains(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_001a" && (int)c[1]! == 2);
        var page = Ui(bench, TutorialUiKind.ShowHtml);
        Assert.Contains("action=\"TE02\"", page.Html, StringComparison.Ordinal);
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
    public async Task Low_hp_fires_CE45_on_any_hp_write_not_only_damage()
    {
        // Mobius PlayerStatus.setCurrentHp (PlayerStatus.java:315-327) tests the 30% threshold inside setCurrentHp, so
        // every writer fires it: the regen tick (PlayerStatus.java:399) and a direct HP write as much as damage.
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("lowhp", "Lowhp", level: 5, quests: [Tutorial()]);
        var p = actor.Player;
        Assert.True(p.MaxHp > 0);

        bench.Rec.Calls.Clear();
        p.CurHp = (int)(p.MaxHp * 0.25); // no damage path involved: a plain HP assignment
        var mark = Ui(bench, TutorialUiKind.QuestionMark);
        Assert.Equal(10, mark.EventId);
        Assert.Equal("1", p.Quests.Find(TutorialScript.QuestId)!.Get("HP"));
        Assert.Contains(bench.Rec.Of(FanoutPlaySound), c => (string)c[2]! == "tutorial_voice_017");

        // Above the threshold the script's own HP == 0 guard keeps it from repeating.
        bench.Rec.Calls.Clear();
        p.CurHp = p.MaxHp;
        p.CurHp = (int)(p.MaxHp * 0.25);
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));
    }

    [Fact]
    public async Task Login_restores_the_stored_bar_and_does_not_fire_CE45_like_mobius()
    {
        // Mobius loads quest states in Quest.playerEnter (EnterWorld.java:350), after UserInfo (EnterWorld.java:153),
        // so at Player.load's setCurrentHp (Player.java:6674) the getQuestState("Q00255_Tutorial") guard inside
        // PlayerStatus.java:320 is null and CE45 never runs on login. The login tutorial event is UC
        // (EnterWorld.java:725-732). The bar itself is still restored from the row, before EnterWorld builds UserInfo.
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer first = await bench.EnterAsync("relogin", "Relogin", level: 5, quests: [Tutorial()]);
        await bench.World.LeaveAsync(first.Session, CancellationToken.None);
        int storedHp = Math.Max(1, first.Player.MaxHp / 4);
        Assert.True(bench.Store.TrySaveVitals(first.Ticket.Account, first.Ticket.CharacterId, default, storedHp, first.Player.MaxMp, 0));

        bench.Rec.Calls.Clear();
        BenchPlayer again = await bench.EnterAsync("relogin", "Relogin", clearRecorder: false);
        // The row bar reaches the live body at load, not at a post-insert restore.
        Assert.Equal(storedHp, again.Player.CurHp);
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));
        Assert.Null(again.Player.Quests.Find(TutorialScript.QuestId)!.Get("HP"));

        // The same threshold through the ordinary write path still fires it.
        again.Player.CurHp = (int)(again.Player.MaxHp * 0.25);
        Assert.Equal(10, Ui(bench, TutorialUiKind.QuestionMark).EventId);
        Assert.Equal("1", again.Player.Quests.Find(TutorialScript.QuestId)!.Get("HP"));
    }

    [Fact]
    public async Task Leaving_detaches_the_hp_hook_so_a_detached_body_cannot_reach_the_tutorial()
    {
        // The hook is dropped with the entity on leave; a write on the detached body after logout must not run the
        // tutorial engine (and must not throw for a world the session no longer belongs to).
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("hooked", "Hooked", level: 5, quests: [Tutorial()]);
        var body = actor.Player;
        Assert.NotNull(body.HpChanged);

        await bench.World.LeaveAsync(actor.Session, CancellationToken.None);
        Assert.Null(body.HpChanged);

        bench.Rec.Calls.Clear();
        body.CurHp = (int)(body.MaxHp * 0.2);
        body.CurHp = (int)(body.MaxHp * 0.1);
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));
        Assert.Empty(bench.Rec.Of(FanoutPlaySound));
    }

    [Fact]
    public async Task Hp_write_off_the_simulation_thread_defers_its_CE45_test_to_the_next_step()
    {
        // The setter runs on whoever wrote the HP. A world that is driven (live loop, or a host that pumps commands)
        // refuses world reads off the step, and the CE45 path reads region ownership for the quest actor's roll, so a
        // write from a handler or flush thread must not run the script there: it defers the test to the next step.
        // Before the deferral the write threw "reading region owners off the simulation thread" (#1212 regression).
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("deferred", "Deferred", level: 5, quests: [Tutorial()]);
        var p = actor.Player;
        var tutorial = p.Quests.Find(TutorialScript.QuestId)!;

        bench.World.DriveRegenAffinity();
        bench.Rec.Calls.Clear();

        // "off" thread write: the world affinity belongs to no thread here, so this is exactly the handler case.
        p.CurHp = (int)(p.MaxHp * 0.25); // hp-write: drives the deferred CE45 path, not damage
        Assert.Empty(bench.Rec.Of(FanoutTutorialUi));
        Assert.Null(tutorial.Get("HP"));

        bench.World.RunSimulationStep();
        var mark = Ui(bench, TutorialUiKind.QuestionMark);
        Assert.Equal(10, mark.EventId);
        Assert.Equal("1", tutorial.Get("HP"));
    }

    [Fact]
    public async Task Two_players_in_Q255_at_once_do_not_cancel_each_others_quest_timer()
    {
        // Mobius Quest.cancelQuestTimers(String name) (Quest.java:308-330) drops every timer stored under that name,
        // and Quest._questTimers (Quest.java:74) is keyed by name alone because each timer also carries its own
        // [npc, player] pair (QuestTimer.equals, QuestTimer.java:95-108). Q255's QTEXMTWO therefore cancels "QT" for
        // the player who reached Ex -2, and its re-arm (Q00255_Tutorial.java:237-238) must not touch another player's
        // pending QT. Observed from outside: each player's own QT still delivers that player's next tutorial page.
        long now = 1_800_000_000_000;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref now)));
        BenchPlayer first = await bench.EnterAsync("tutA", "TuteeA", quests: [Tutorial()]);
        BenchPlayer second = await bench.EnterAsync("tutB", "TuteeB", quests: [Tutorial()]);

        // The two tutorials start five seconds apart, so their 10 s QT timers fall due at different moments.
        bench.World.NetEnterWorldTutorial(first.Session);
        Interlocked.Add(ref now, 5_000);
        bench.World.NetEnterWorldTutorial(second.Session);
        Assert.Equal("-2", first.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));
        Assert.Equal("-2", second.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));

        // Only the first player's QT is due. Reaching Ex -2 → -3 runs cancelQuestTimers("QT") and re-arms "QT".
        Interlocked.Add(ref now, 5_000);
        bench.World.AdvanceQuestTimers(now);
        Assert.Equal("-3", first.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));
        Assert.Equal("-2", second.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));

        // The second player's QT must still fire and deliver the same first step to that player.
        bench.Rec.Calls.Clear();
        Interlocked.Add(ref now, 5_000);
        bench.World.AdvanceQuestTimers(now);
        Assert.Equal("-3", second.Player.Quests.Find(TutorialScript.QuestId)!.Get("Ex"));
        var voice = Assert.Single(bench.Rec.Of(FanoutPlaySound));
        Assert.Equal((second.Session.ObjectId, "tutorial_voice_001a"),
            (Assert.IsType<int[]>(voice[0]).Single(), (string)voice[2]!));
        var step = Assert.Single(bench.Rec.Of(FanoutTutorialUi));
        Assert.Equal(second.Session.ObjectId, Assert.IsType<int[]>(step[0]).Single());
        Assert.Equal(TutorialUiKind.ShowHtml, Assert.IsType<TutorialUiNetMsg>(step[1]).Kind);
    }

    [Fact]
    public async Task Gremlin_drops_the_blue_gem_on_the_ground_and_its_pickup_reaches_the_tutorial()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("gem", "Gemmer", quests: [
            Tutorial(("Ex", "2")),
            new QuestSaveRow(TutorialScript.T0QuestId, (int)QuestPhase.Started, [new QuestSaveVar("step", "1")])
        ]);
        var p = actor.Player;
        var mob = bench.World.SpawnMonsterAt(Gremlin, p.X + 20, p.Y, p.Z);
        int before = bench.World.GroundItemCount();
        bench.World.ApplyQuestKillEntity(p, mob);

        Assert.Equal(before + 1, bench.World.GroundItemCount());
        Assert.Equal(0, actor.Inventory.CountOf(Gem));
        Assert.True(bench.World.TryGetEntityById(bench.World.FindGroundObjectId(), out var ground));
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

    [Fact]
    public async Task Quest_dialog_page_expands_object_id_like_every_other_npc_page()
    {
        // Q999 first talk at Grand Master Roien 30008 (step 3..4) serves 30008-first_talk-006.htm, which carries
        // <a action="bypass -h npc_%objectId%_Quest">. Mobius Npc.insertObjectIdAndShowChatWindow (Npc.java:735)
        // substitutes the object id before the page leaves the server; the quest dialog path must do the same.
        var master = Assert.Single(
            SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId).Npcs,
            row => row.NpcId == 30008);
        var bench = Village();
        BenchPlayer actor = await bench.EnterAsync("gmpupil", "Pupil", level: 5, x: master.X, y: master.Y, z: master.Z,
            quests: [Tutorial(), new QuestSaveRow(TutorialScript.T0QuestId, (int)QuestPhase.Started, [new QuestSaveVar("step", "3")])]);

        Assert.Null(await actor.Talk(master.ObjectId));
        string html = LastHtml(bench);
        Assert.Contains("Grand Master Roien", html, StringComparison.Ordinal);
        Assert.Contains($"npc_{master.ObjectId}_Quest", html, StringComparison.Ordinal);
        Assert.DoesNotContain("%objectId%", html, StringComparison.Ordinal);
    }

    static WorldBench Village()
    {
        var village = SpawnCatalog.LoadDefault().GetMap(SpawnCatalog.TalkingIslandVillageMapId);
        return new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                [SpawnCatalog.TalkingIslandVillageMapId] = village
            }),
            mapId: SpawnCatalog.TalkingIslandVillageMapId
);
    }

    static string LastHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(bench.Rec.Of(nameof(FanoutNpcHtml)).Last()[1]).Html;

    const string FanoutNpcHtml = "FanoutNpcHtml";
    const string FanoutInventoryUpdate = "FanoutInventoryUpdate";
    const string FanoutTutorialUi = "FanoutTutorialUi";
    const string FanoutPlaySound = "FanoutPlaySound";
    const string FanoutQuestDirection = "FanoutQuestDirection";
}
