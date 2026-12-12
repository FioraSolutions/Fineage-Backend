using Fineage.Game;
using Fineage.Game.Quests;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class QuestTutorialAndRewardCatalogTests
{
    [Fact]
    public void Tutorial_scripts_load_as_hidden_states_and_journal_rewards_load_from_pack()
    {
        var data = GameData.LoadDefault();
        foreach (int id in new[] { TutorialScript.QuestId, TutorialScript.T0QuestId, TutorialScript.NewbieGuideQuestId })
        {
            var quest = data.Quests.Find(id);
            Assert.NotNull(quest);
            Assert.True(quest!.Hidden);
            Assert.False(quest.Abortable);
            Assert.DoesNotContain(quest.Dialogs, d => d.Hook == QuestHook.Talk);
        }

        // Q255 pages are the original Mobius files, served from the quest folder. The page's `link TE02` anchor
        // ships as `TE02`: the retail client strips the `link` verb before RequestTutorialLinkHtml, and Fineage
        // forwards the action verbatim, so the generator folds the verb (scripts/gen_t0_tutorial.py).
        var q255 = data.Quests.Find(TutorialScript.QuestId)!;
        var welcome = q255.Dialogs
            .Where(d => d.Event == "QT" && d.Classes is [0])
            .SelectMany(d => d.Ops).OfType<TutorialUiOp>().Single(o => o.Kind == TutorialUiWireKind.ShowHtml);
        Assert.Contains("action=\"TE02\"", welcome.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("action=\"link ", welcome.Html, StringComparison.Ordinal);
        Assert.EndsWith("tutorial_human_fighter001.htm", welcome.HtmlKey, StringComparison.Ordinal);

        var q998 = data.Quests.Quests.FirstOrDefault(q => q.Id == 998);
        Assert.NotNull(q998);
        Assert.Equal(4, q998!.JournalRewards.Count);
    }

    [Fact]
    public void Hidden_tutorial_states_never_reach_the_quest_list()
    {
        var data = GameData.LoadDefault();
        var machine = new QuestMachine(data.Quests, data.Items, () => 0.0);
        var journal = QuestJournal.Load([new QuestSaveRow(TutorialScript.QuestId, (int)QuestPhase.Started, [new QuestSaveVar("Ex", "4")])]);
        var bag = new PlayerInventory(data.Items);
        Assert.True(machine.FirstTalk(journal, bag, 30598, "Newbie Guide", new QuestActor(0, 1, 0)).Ok);

        var list = machine.List(journal);
        Assert.Empty(list.Active);
        Assert.Empty(list.CompletedQuestIds);
        Assert.Equal(0, machine.VisibleStartedCount(journal));
    }
}
