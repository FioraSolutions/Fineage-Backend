using Fineage.Game.Quests;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Mobius CT0 newbie tutorial (Q00255_Tutorial + Q00999_T0Tutorial + NewbieHelper) through the quest engine: the event
/// strings the zone forwards, in the order a new human fighter meets them on Talking Island.
/// </summary>
public sealed class NewbieTutorialChainTests
{
    const int Helper = 30009, Roien = 30008, Guide = 30598, Gremlin = 18342;
    const int Gem = 6353, Recommendation = 1067, Soulshot = 5789, Spiritshot = 5790, Token = 8542, Scroll = 8594;

    sealed class Run
    {
        public readonly QuestMachine M;
        public readonly PlayerInventory Bag;
        public QuestJournal J;
        public QuestActor Me;

        public Run(int classId, int race, int level = 1)
        {
            var data = GameData.LoadDefault();
            M = new QuestMachine(data.Quests, data.Items, () => 0.0);
            Bag = new PlayerInventory(data.Items);
            // Mobius CharacterCreate → startTutorialQuest: the new character carries Q255 STARTED.
            J = QuestJournal.Load([new QuestSaveRow(TutorialScript.QuestId, (int)QuestPhase.Started, [])]);
            Me = new QuestActor(race, level, classId);
        }

        public QuestOutcome Tutorial(string raw)
        {
            string? evt = TutorialScript.Event(raw, out string? error);
            Assert.Null(error);
            Assert.NotNull(evt);
            return M.ScriptEvent(J, Bag, TutorialScript.QuestId, evt!, Me);
        }

        public QuestOutcome Timer(string name) => M.ScriptEvent(J, Bag, TutorialScript.T0QuestId, name, Me);

        public string? Ex => J.Find(TutorialScript.QuestId)!.Get("Ex");
        public string? T0(string key) => J.Find(TutorialScript.T0QuestId)?.Get(key);
    }

    static T Fx<T>(QuestOutcome outcome) where T : QuestOp => outcome.ClientFx.OfType<T>().Single();

    static TutorialUiOp Ui(QuestOutcome outcome, TutorialUiWireKind kind) =>
        outcome.ClientFx.OfType<TutorialUiOp>().Single(o => o.Kind == kind);

    [Fact]
    public void Human_fighter_runs_create_gem_helper_grand_master_guide_like_mobius()
    {
        var r = new Run(classId: 0, race: 0);

        // Enter world: UC with ucMemo 0 arms the 10 s QT timer, Ex -2.
        var uc = r.Tutorial(TutorialScript.EnterWorld);
        Assert.True(uc.Ok);
        Assert.Equal(new QuestTimerChange(TutorialScript.QuestId, new StartTimerOp("QT", 10000)), Assert.Single(uc.Timers));
        Assert.Equal("-2", r.Ex);

        // QT at Ex -2: class voice + welcome page, timer re-armed for 30 s.
        var qt = r.Tutorial("QT");
        Assert.Equal("tutorial_voice_001a", Fx<VoiceOp>(qt).Name);
        Assert.EndsWith("tutorial_human_fighter001.htm", Ui(qt, TutorialUiWireKind.ShowHtml).HtmlKey, StringComparison.Ordinal);
        Assert.Equal(new QuestOp[] { new CancelTimerOp("QT"), new StartTimerOp("QT", 30000) }, qt.Timers.Select(t => t.Op));
        Assert.Equal("-3", r.Ex);
        Assert.True(qt.Hidden);

        // Page link TE02 (TE + parseInt("02")): voice 003, page 02, client event 1.
        var te = r.Tutorial("TE02");
        Assert.Equal("tutorial_voice_003", Fx<VoiceOp>(te).Name);
        Assert.Equal(1, Ui(te, TutorialUiWireKind.EnableClientEvent).Id);
        Assert.Equal("-5", r.Ex);

        // Client events 1 → 2 → 8: the last one points the radar at the Newbie Helper.
        Assert.Equal(2, Ui(r.Tutorial(TutorialScript.ClientEvent(1)), TutorialUiWireKind.EnableClientEvent).Id);
        Assert.Equal(8, Ui(r.Tutorial(TutorialScript.ClientEvent(2)), TutorialUiWireKind.EnableClientEvent).Id);
        var ce8 = r.Tutorial(TutorialScript.ClientEvent(8));
        Assert.Equal(new RadarOp(-71424, 258336, -3109), Fx<RadarOp>(ce8));
        Assert.Equal("1", r.J.Find(TutorialScript.QuestId)!.Get("ucMemo"));

        // Newbie Helper first talk (step 0, Ex < 0): Ex 0, step 1, TimerEx_NewbieHelper; fighter page 30530-01.
        var hello = r.M.FirstTalk(r.J, r.Bag, Helper, "Newbie Helper", r.Me);
        Assert.True(hello.Ok);
        Assert.Equal(new RemoveRadarOp(-71424, 258336, -3109), hello.ClientFx.OfType<RemoveRadarOp>().Single());
        Assert.Contains("Newbie Helper", hello.Html, StringComparison.Ordinal);
        Assert.Equal("0", r.Ex);
        Assert.Equal("1", r.T0("step"));
        Assert.Equal(QuestPhase.Started, r.J.Find(TutorialScript.T0QuestId)!.Phase);
        Assert.Equal(new QuestTimerChange(TutorialScript.T0QuestId, new StartTimerOp("TimerEx_NewbieHelper", 30000)), Assert.Single(hello.Timers));
        Assert.Empty(r.M.List(r.J).Active);

        var timer = r.Timer("TimerEx_NewbieHelper");
        Assert.Equal("tutorial_voice_009a", Fx<VoiceOp>(timer).Name);
        Assert.Equal("1", r.Ex);

        // First gremlin: Ex <= 1 → voice 011, question mark 3, Ex 2 (no gem yet). Second: the gem drops at the mob.
        var kill1 = r.M.OnKill(r.J, r.Bag, Gremlin, r.Me);
        Assert.Equal(3, Ui(kill1, TutorialUiWireKind.QuestionMark).Id);
        Assert.Empty(kill1.NpcDrops);
        Assert.Equal("2", r.Ex);
        var kill2 = r.M.OnKill(r.J, r.Bag, Gremlin, r.Me);
        Assert.Equal(new NpcDropOp(Gem, 1), Assert.Single(kill2.NpcDrops));
        Assert.Equal(0, r.Bag.CountOf(Gem));

        // The zone puts it on the ground; picking it up fires CE6353.
        r.Bag.Add(Gem, 1);
        var pick = r.Tutorial(TutorialScript.PickedUp(Gem));
        Assert.Equal(5, Ui(pick, TutorialUiWireKind.QuestionMark).Id);
        Assert.Equal("1", r.J.Find(TutorialScript.QuestId)!.Get("Gemstone"));
        Assert.False(r.Tutorial(TutorialScript.PickedUp(Gem)).Ok); // once

        // Helper with the gem: recommendation + 200 novice soulshots, Ex 3, ucMemo 3.
        var gem = r.M.FirstTalk(r.J, r.Bag, Helper, "Newbie Helper", r.Me);
        Assert.True(gem.Ok);
        Assert.Equal(0, r.Bag.CountOf(Gem));
        Assert.Equal(1, r.Bag.CountOf(Recommendation));
        Assert.Equal(200, r.Bag.CountOf(Soulshot));
        Assert.Equal("3", r.Ex);
        Assert.Equal("tutorial_voice_026", Fx<VoiceOp>(gem).Name);
        Assert.Equal("tutorial_voice_010a", Fx<VoiceOp>(r.Timer("TimerEx_NewbieHelper")).Name);
        Assert.Equal("4", r.Ex);

        // Grand Master Roien: the recommendation for 50 SP, the radar to the Newbie Guide, the 60 s GM timer.
        var master = r.M.AdvEvent(r.J, r.Bag, TutorialScript.T0QuestId, Roien, "30008_02", r.Me);
        Assert.True(master.Ok);
        Assert.Equal(0, r.Bag.CountOf(Recommendation));
        Assert.Equal(400, r.Bag.CountOf(Soulshot));
        Assert.Equal(50, master.Sp);
        Assert.Equal(new RadarOp(-84058, 243239, -3730), Fx<RadarOp>(master));
        Assert.Equal("1", r.T0("onlyone"));
        Assert.Equal(7, Ui(r.Timer("TimerEx_GrandMaster"), TutorialUiWireKind.QuestionMark).Id);

        // Newbie Guide at Ex 4: shots, 12 tokens, 2 scrolls once; the NPC's own chat window follows (no page).
        var guide = r.M.FirstTalk(r.J, r.Bag, Guide, "Newbie Guide", r.Me);
        Assert.True(guide.Ok);
        Assert.Equal(new RemoveRadarOp(-84058, 243239, -3730), guide.ClientFx.OfType<RemoveRadarOp>().Single());
        Assert.Equal("", guide.Html);
        Assert.Equal(600, r.Bag.CountOf(Soulshot));
        Assert.Equal(12, r.Bag.CountOf(Token));
        Assert.Equal(2, r.Bag.CountOf(Scroll));
        Assert.Equal(QuestPhase.Completed, r.J.Find(TutorialScript.NewbieGuideQuestId)!.Phase);
        r.M.FirstTalk(r.J, r.Bag, Guide, "Newbie Guide", r.Me);
        Assert.Equal(12, r.Bag.CountOf(Token));
        Assert.Empty(r.M.List(r.J).Active);
    }

    [Fact]
    public void Human_mystic_gets_spiritshots_from_helper_and_guide()
    {
        var r = new Run(classId: 10, race: 0);
        var j = QuestJournal.Load([
            new QuestSaveRow(TutorialScript.QuestId, (int)QuestPhase.Started, [new QuestSaveVar("Ex", "2")]),
            new QuestSaveRow(TutorialScript.T0QuestId, (int)QuestPhase.Started, [new QuestSaveVar("step", "1")])
        ]);
        r.J = j;
        r.Bag.Add(Gem, 1);
        var gem = r.M.FirstTalk(r.J, r.Bag, 30019, "Newbie Helper", r.Me);
        Assert.True(gem.Ok);
        Assert.Equal(100, r.Bag.CountOf(Spiritshot));
        Assert.Equal("tutorial_voice_027", Fx<VoiceOp>(gem).Name);

        r.J.Find(TutorialScript.QuestId)!.Set("Ex", "4");
        Assert.True(r.M.FirstTalk(r.J, r.Bag, Guide, "Newbie Guide", r.Me).Ok);
        Assert.Equal(200, r.Bag.CountOf(Spiritshot));
    }

    [Fact]
    public void Newbie_guide_gift_needs_tutorial_ex_four_and_level_below_18()
    {
        var r = new Run(classId: 0, race: 0);
        r.M.FirstTalk(r.J, r.Bag, Guide, "Newbie Guide", r.Me);
        Assert.Equal(0, r.Bag.CountOf(Token));
        r.J.Find(TutorialScript.QuestId)!.Set("Ex", "4");
        r.Me = r.Me with { Level = 18 };
        r.M.FirstTalk(r.J, r.Bag, Guide, "Newbie Guide", r.Me);
        Assert.Equal(0, r.Bag.CountOf(Token));
        Assert.Null(r.J.Find(TutorialScript.NewbieGuideQuestId));
    }

    [Theory]
    [InlineData("TE02", "TE2")]
    [InlineData("TE012", "TE12")]
    [InlineData("TE00", "TE0")]
    [InlineData("UC", "UC")]
    [InlineData("QT", "QT")]
    [InlineData("CE45", "CE45")]
    [InlineData("QM05", "QM5")]
    public void Tutorial_events_read_like_mobius_onEvent(string raw, string expected) =>
        Assert.Equal(expected, TutorialScript.Event(raw, out _));

    [Theory]
    [InlineData("TE")]
    [InlineData("close")]
    [InlineData("bypass")]
    public void Unhandled_tutorial_strings_are_no_events(string raw)
    {
        Assert.Null(TutorialScript.Event(raw, out string? error));
        Assert.Null(error);
    }

    /// <summary>
    /// The page anchor carries the event, not the <c>link</c> verb: a raw Mobius <c>action="link TE02"</c> would
    /// reach <c>TutorialScript.Event</c> as the string <c>link TE02</c> and select no branch, so the tutorial would
    /// stall on its first page. The generator folds the verb (issue #1211); this pins what the fold protects.
    /// </summary>
    [Theory]
    [InlineData("link TE02")]
    [InlineData("link TE023")]
    [InlineData("link close")]
    public void A_page_that_kept_its_link_verb_selects_no_tutorial_event(string raw) =>
        Assert.Null(TutorialScript.Event(raw, out _));

    [Fact]
    public void Unparsable_tutorial_number_names_the_event()
    {
        Assert.Null(TutorialScript.Event("CEx", out string? error));
        Assert.Contains("CEx", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Death_low_hp_and_level_events_fire_once_like_mobius()
    {
        var r = new Run(classId: 0, race: 0);
        var died = r.Tutorial(TutorialScript.Died);
        Assert.Equal(8, Ui(died, TutorialUiWireKind.QuestionMark).Id);
        Assert.Equal(0, Ui(died, TutorialUiWireKind.EnableClientEvent).Id);
        Assert.False(r.Tutorial(TutorialScript.Died).Ok);

        var low = r.Tutorial(TutorialScript.LowHp);
        Assert.Equal(10, Ui(low, TutorialUiWireKind.QuestionMark).Id);
        Assert.Equal(800000, Ui(low, TutorialUiWireKind.EnableClientEvent).Id);
        Assert.False(r.Tutorial(TutorialScript.LowHp).Ok);

        // Level 5 fighter: question mark 9 once; level 6 base class: 24.
        r.Me = r.Me with { Level = 5 };
        Assert.Equal(9, Ui(r.Tutorial(TutorialScript.LevelUp), TutorialUiWireKind.QuestionMark).Id);
        Assert.False(r.Tutorial(TutorialScript.LevelUp).Ok);
        r.Me = r.Me with { Level = 6 };
        Assert.Equal(24, Ui(r.Tutorial(TutorialScript.LevelUp), TutorialUiWireKind.QuestionMark).Id);

        // Mobius: CE30/CE45 only below level 10.
        var old = new Run(classId: 0, race: 0, level: 10);
        Assert.False(old.Tutorial(TutorialScript.Died).Ok);
    }

    [Fact]
    public void Question_mark_one_points_the_radar_at_the_newbie_helper_of_the_race()
    {
        var r = new Run(classId: 18, race: 1);
        var qm = r.Tutorial(TutorialScript.QuestionMark(1));
        Assert.Equal(new RadarOp(46112, 41200, -3504), Fx<RadarOp>(qm));
        Assert.EndsWith("tutorial_elf007.htm", Ui(qm, TutorialUiWireKind.ShowHtml).HtmlKey, StringComparison.Ordinal);
        Assert.Equal("-5", r.Ex);
        // The page is the last effect (Mobius showTutorialHTML after the script body).
        Assert.IsType<TutorialUiOp>(qm.ClientFx[^1]);
    }

    [Fact]
    public void Close_links_close_the_tutorial_window()
    {
        var r = new Run(classId: 0, race: 0);
        Assert.Equal(TutorialUiWireKind.CloseHtml, Assert.Single(r.Tutorial("TE00").ClientFx.OfType<TutorialUiOp>()).Kind);
        var te1 = r.Tutorial("TE01");
        Assert.Equal(1, Ui(te1, TutorialUiWireKind.QuestionMark).Id);
        Assert.Equal("-4", r.Ex);
        Assert.Equal("tutorial_voice_008", Fx<VoiceOp>(r.Tutorial("QT")).Name);
        Assert.Equal("-5", r.Ex);
    }
}
