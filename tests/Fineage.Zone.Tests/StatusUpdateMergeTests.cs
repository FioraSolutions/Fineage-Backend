using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class StatusUpdateMergeTests
{
    const int Hp = InterludeStatus.CurHp;
    const int Mp = InterludeStatus.CurMp;

    [Fact]
    public void Mp_only_self_after_broader_hp_update_keeps_latest_hp_for_self()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int self = 1;
        const int other = 2;
        const int entity = 7;

        fanout.Begin();
        bridge.FanoutStatusUpdate([self], Msg(entity, (Hp, 80)));
        bridge.FanoutStatusUpdate([self, other], Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate([self], Msg(entity, (Mp, 12)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, self, entity));
    }

    [Theory]
    [InlineData(new[] { 1 }, new[] { 1, 2 }, new[] { 1 })]
    [InlineData(new[] { 1, 2 }, new[] { 1 }, new[] { 1, 2 })]
    public void Every_watcher_sees_the_latest_cur_hp_after_mixed_audiences(int[] first, int[] second, int[] third)
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int entity = 9;

        fanout.Begin();
        bridge.FanoutStatusUpdate(first, Msg(entity, (Hp, 80)));
        bridge.FanoutStatusUpdate(second, Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate(third, Msg(entity, (Mp, 4)));
        fanout.Seal();
        fanout.Drain();

        foreach (int watcher in new[] { 1, 2 })
            Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, watcher, entity));
    }

    [Fact]
    public void Skill_cost_hp_plus_mp_only_preserves_hp_is_skill_cost()
    {
        var merged = Merge(Msg(1, (Hp, 90), skillCost: true), Msg(1, (Mp, 3)));
        Assert.True(merged.HpIsSkillCost);
        Assert.Equal(90, Attr(merged, Hp));
        Assert.Equal(3, Attr(merged, Mp));
    }

    [Fact]
    public void Skill_cost_hp_plus_damage_hp_are_not_merged_in_batch()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int watcher = 1;
        const int entity = 3;

        fanout.Begin();
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 90), skillCost: true));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 70)));
        fanout.Seal();
        fanout.Drain();

        var toWatcher = rec.Sent.Where(line => line.StartsWith("[1]")).ToList();
        Assert.Equal(2, toWatcher.Count);
        Assert.Contains("9=90", toWatcher[0]);
        Assert.Contains("9=70", toWatcher[1]);
    }

    [Fact]
    public void Two_skill_cost_hp_updates_merge_with_flag_true()
    {
        var merged = Merge(Msg(1, (Hp, 90), skillCost: true), Msg(1, (Hp, 88), skillCost: true));
        Assert.True(merged.HpIsSkillCost);
        Assert.Equal(88, Attr(merged, Hp));
    }

    static StatusUpdateMsg Merge(StatusUpdateMsg older, StatusUpdateMsg newer)
    {
        var tracker = new Dictionary<int, StatusUpdateMerge.AuthoritativeHp>();
        StatusUpdateMerge.NotePublished(older, tracker);
        StatusUpdateMerge.AuthoritativeHp? authoritative =
            StatusUpdateMerge.TryGetLatest(older.ObjectId, tracker);
        Assert.True(OutboxingWorldEventPublisher.TryMergeStatus(older, newer, authoritative, out StatusUpdateMsg merged));
        return merged;
    }

    static StatusUpdateMsg Msg(int objectId, (int Id, int Value) attribute, bool skillCost = false) => new()
    {
        ObjectId = objectId,
        AttributeIds = [attribute.Id],
        Values = [attribute.Value],
        HpIsSkillCost = skillCost
    };

    static StatusUpdateMsg Msg(int objectId, (int Id, int Value) first, (int Id, int Value) second, bool skillCost = false) => new()
    {
        ObjectId = objectId,
        AttributeIds = [first.Id, second.Id],
        Values = [first.Value, second.Value],
        HpIsSkillCost = skillCost
    };

    static int Attr(StatusUpdateMsg msg, int id)
    {
        int index = Array.IndexOf(msg.AttributeIds, id);
        Assert.True(index >= 0);
        return msg.Values[index];
    }

    static int FinalCurHpForWatcher(List<string> sent, int watcher, int entity)
    {
        int hp = -1;
        foreach (string line in sent)
        {
            if (!TryParseStatusLine(line, out int[] audience, out int objectId, out var attributes))
                continue;
            if (objectId != entity || !audience.Contains(watcher) || !attributes.TryGetValue(Hp, out int value))
                continue;
            hp = value;
        }

        Assert.True(hp >= 0, "watcher never received CurHp");
        return hp;
    }

    static bool TryParseStatusLine(string line, out int[] audience, out int objectId, out Dictionary<int, int> attributes)
    {
        audience = [];
        objectId = 0;
        attributes = new Dictionary<int, int>();
        int endAudience = line.IndexOf(']');
        if (endAudience < 1 || line[0] != '[')
            return false;
        audience = line[1..endAudience].Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(int.Parse).ToArray();
        string rest = line[(endAudience + 2)..];
        int space = rest.IndexOf(' ');
        if (space < 0)
            return false;
        objectId = int.Parse(rest[..space]);
        string attrs = rest[(space + 1)..];
        if (string.IsNullOrEmpty(attrs))
            return true;
        foreach (string pair in attrs.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            attributes[int.Parse(pair[..eq])] = int.Parse(pair[(eq + 1)..]);
        }

        return true;
    }

    static StatusUpdateMsg DecodeLine(string line)
    {
        Assert.True(TryParseStatusLine(line, out _, out int objectId, out var attributes));
        return new StatusUpdateMsg
        {
            ObjectId = objectId,
            AttributeIds = [.. attributes.Keys],
            Values = [.. attributes.Values]
        };
    }
}