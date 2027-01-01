using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class NewbieShotQuestOracleTests
{
    static QaWorldSnapshot Snap(
        int classId = 0,
        int level = 1,
        long adena = 0,
        params (int itemId, int count)[] items)
    {
        var bag = items.Select((t, i) => new QaBagEntry(100 + i, t.itemId, t.count, -1, "")).ToList();
        bag.Add(new QaBagEntry(200, 57, (int)adena, -1, ""));
        return new QaWorldSnapshot(
            1,
            0,
            0,
            0,
            100,
            100,
            50,
            50,
            level,
            classId,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], bag.Where(e => e.ItemId != 57).ToList(), adena, level),
            [],
            DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Fresh_human_fighter_hunts_gremlin_for_gem_first()
    {
        var snap = Snap(classId: 0, level: 1);
        var step = NewbieShotQuestOracle.NextStep(snap);
        Assert.Equal(NewbieShotQuestAction.HuntGremlin, step.Action);
        Assert.Equal(18342, step.FightNpcTemplateId);
    }

    [Fact]
    public void With_gem_talks_newbie_helper()
    {
        var snap = Snap(items: (NewbieShotQuestOracle.BlueGemItemId, 1));
        var step = NewbieShotQuestOracle.NextStep(snap);
        Assert.Equal(NewbieShotQuestAction.TalkNewbieHelper, step.Action);
        Assert.Equal(30009, step.NpcTemplateId);
    }

    [Fact]
    public void With_recommendation_talks_grand_master_on_talking_island()
    {
        var snap = Snap(items: (1067, 1));
        var step = NewbieShotQuestOracle.NextStep(snap);
        Assert.Equal(NewbieShotQuestAction.TalkGrandMaster, step.Action);
        Assert.Equal(30008, step.NpcTemplateId);
        Assert.Contains("30008_02", step.BypassCommand, StringComparison.Ordinal);
    }

    [Fact]
    public void After_many_shots_seeks_newbie_guide_before_level_cap()
    {
        var snap = Snap(items: (NewbieShotQuestOracle.NoviceSoulshotItemId, 120));
        var step = NewbieShotQuestOracle.NextStep(snap);
        Assert.Equal(NewbieShotQuestAction.TalkNewbieGuide, step.Action);
        Assert.Equal(30598, step.NpcTemplateId);
    }

    [Fact]
    public void Guide_gift_complete_stops_newbie_quest_pursuit()
    {
        var snap = Snap(items: (NewbieShotQuestOracle.NewbieTravelTokenItemId, 12));
        Assert.False(NewbieShotQuestOracle.ShouldPursueNewbieShotQuest(snap, minShotStack: 50));
    }
}