using Fineage.Game.Quests;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>Issue #811 batch6 — kill gaps, tutorial structural ops (scripts/gen_quests_partial_batch6.py).</summary>
public sealed class QuestPartialBatch6Tests
{
    static readonly int[] KillWiredQuests = [335, 336, 348, 385, 508, 509, 646, 649, 659];

    static (QuestMachine M, PlayerInventory Bag, QuestJournal J) Setup(double roll = 0.0)
    {
        var data = GameData.LoadDefault();
        return (new QuestMachine(data.Quests, data.Items, () => roll), new PlayerInventory(data.Items), new QuestJournal());
    }

    static QuestActor Any(int level) => new(0, level, 0);

    [Theory]
    [MemberData(nameof(KillWiredQuestIds))]
    public void Pack_lists_mobius_kill_npc_ids(int questId)
    {
        var q = GameData.LoadDefault().Quests.Quests.First(x => x.Id == questId);
        Assert.Contains(q.Dialogs, d => d.Hook == QuestHook.Kill);
    }

    public static IEnumerable<object[]> KillWiredQuestIds() =>
        KillWiredQuests.Select(id => new object[] { id });

    [Fact]
    public void Q255_datapack_has_create_start_and_complete_ops()
    {
        var q = GameData.LoadDefault().Quests.Quests.First(x => x.Id == TutorialScript.QuestId);
        var ops = q.Dialogs.SelectMany(d => d.Ops).ToList();
        Assert.Contains(ops, o => o is CreateOp);
        Assert.Contains(ops, o => o is StartOp);
        Assert.Contains(ops, o => o is CompleteOp);
    }

    [Fact]
    public void Q999_datapack_has_complete_op_for_audit()
    {
        var q = GameData.LoadDefault().Quests.Quests.First(x => x.Id == TutorialScript.T0QuestId);
        Assert.Contains(q.Dialogs.SelectMany(d => d.Ops), o => o is CompleteOp);
    }

    [Fact]
    public void Q659_fairy_breath_drops_and_rewards()
    {
        var (m, bag, j) = Setup(0.01);
        const int Q = 659, Galatea = 30634, Breath = 8286;
        var me = Any(26);
        Assert.False(m.AdvEvent(j, bag, Q, Galatea, "30634-03", new QuestActor(0, 20, 0)).Ok);
        Assert.True(m.AdvEvent(j, bag, Q, Galatea, "30634-03", me).Ok);
        for (int i = 0; i < 3; i++)
            m.OnPartyKill(j, bag, Q, 21026, me);
        Assert.True(bag.CountOf(Breath) >= 1);

        Assert.True(m.AdvEvent(j, bag, Q, Galatea, "30634-06", me).Ok);
        Assert.Equal(0, bag.CountOf(Breath));
        Assert.True(bag.CountOf(57) > 0);

        Assert.True(m.AdvEvent(j, bag, Q, Galatea, "30634-08", me).Ok);
        Assert.Null(j.Find(Q));
    }

    [Fact]
    public void Q649_two_hundred_marks_then_turn_in()
    {
        var (m, bag, j) = Setup(0.0);
        const int Q = 649, Obi = 32052, Mark = 8099;
        var me = Any(30);
        Assert.True(m.AdvEvent(j, bag, Q, Obi, "32052-03", me).Ok);

        for (int i = 0; i < 200; i++)
            m.OnPartyKill(j, bag, Q, 22026, me);
        Assert.Equal(200, bag.CountOf(Mark));
        Assert.Equal(2, j.Find(Q)!.Cond);

        Assert.True(m.AdvEvent(j, bag, Q, Obi, "32052-3", me).Ok);
        Assert.Equal(0, bag.CountOf(Mark));
        Assert.Equal(21698, bag.CountOf(57));
        Assert.Null(j.Find(Q));
    }

    [Fact]
    public void Q508_raid_mark_turn_in()
    {
        var (m, bag, j) = Setup(0.0);
        const int Q = 508, Violet = 30868, Skylark = 8277, Raid = 25252;
        var me = Any(10);
        Assert.True(m.AdvEvent(j, bag, Q, Violet, "1", me).Ok);
        Assert.Equal("1", j.Find(Q)!.Get("raid"));

        m.OnKill(j, bag, Raid, me);
        Assert.Equal(1, bag.CountOf(Skylark));

        Assert.True(m.Talk(j, bag, Q, Violet, me).Ok);
        Assert.Equal(0, bag.CountOf(Skylark));
        Assert.Equal(6500, bag.CountOf(57));
        Assert.Null(j.Find(Q));
    }

    [Fact]
    public void Q336_kill_hooks_cover_fifty_one_mobius_targets()
    {
        var q = GameData.LoadDefault().Quests.Quests.First(x => x.Id == 336);
        var killNpcs = q.Dialogs.Where(d => d.Hook == QuestHook.Kill).Select(d => d.NpcId).Distinct().ToList();
        Assert.True(killNpcs.Count >= 51);
    }
}