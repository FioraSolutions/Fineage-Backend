using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class StatusUpdateMergeTests
{
    const int Hp = InterludeStatus.CurHp;
    const int MaxHp = InterludeStatus.MaxHp;
    const int Mp = InterludeStatus.CurMp;
    const int MaxMp = InterludeStatus.MaxMp;
    const int Cp = InterludeStatus.CurCp;
    const int MaxCp = InterludeStatus.MaxCp;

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

        var lines = StatusLinesFor(rec.Sent, self, entity);
        Assert.Equal(3, lines.Count);
        Assert.Contains("9=80", lines[0]);
        Assert.Contains("9=30", lines[1]);
        Assert.Contains("11=12", lines[2]);
        Assert.DoesNotContain("9=", lines[2]);
        Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, self, entity));
    }

    [Fact]
    public void Skill_then_damage_then_mp_on_one_audience_batch_keeps_two_frames()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int watcher = 1;
        const int entity = 4;

        fanout.Begin();
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 90), skillCost: true));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 70)));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Mp, 5)));
        fanout.Seal();
        fanout.Drain();

        var lines = StatusLinesFor(rec.Sent, watcher, entity);
        Assert.Equal(2, lines.Count);
        Assert.Contains("9=90", lines[0]);
        Assert.Contains("skillcost", lines[0]);
        Assert.Contains("9=70", lines[1]);
        Assert.Contains("11=5", lines[1]);
    }

    [Fact]
    public void Skill_then_damage_then_mp_self_preserves_three_frames_for_self()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int self = 1;
        const int other = 2;
        const int entity = 5;

        fanout.Begin();
        bridge.FanoutStatusUpdate([self], Msg(entity, (Hp, 90), skillCost: true));
        bridge.FanoutStatusUpdate([self, other], Msg(entity, (Hp, 70)));
        bridge.FanoutStatusUpdate([self], Msg(entity, (Mp, 5)));
        fanout.Seal();
        fanout.Drain();

        var lines = StatusLinesFor(rec.Sent, self, entity);
        Assert.Equal(3, lines.Count);
        Assert.Contains("9=90", lines[0]);
        Assert.Contains("skillcost", lines[0]);
        Assert.Contains("9=70", lines[1]);
        Assert.DoesNotContain("skillcost", lines[1]);
        Assert.Contains("11=5", lines[2]);
        Assert.DoesNotContain("9=", lines[2]);
    }

    [Fact]
    public void Skill_then_damage_all_then_skill_self_does_not_merge_across_damage()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int self = 1;
        const int entity = 8;

        fanout.Begin();
        bridge.FanoutStatusUpdate([self], Msg(entity, (Hp, 90), skillCost: true));
        bridge.FanoutStatusUpdate([self, 2], Msg(entity, (Hp, 70)));
        bridge.FanoutStatusUpdate([self], Msg(entity, (Hp, 60), skillCost: true));
        fanout.Seal();
        fanout.Drain();

        var lines = StatusLinesFor(rec.Sent, self, entity);
        Assert.Equal(3, lines.Count);
        Assert.Contains("9=90", lines[0]);
        Assert.Contains("9=70", lines[1]);
        Assert.Contains("9=60", lines[2]);
        Assert.Contains("skillcost", lines[2]);
    }

    [Fact]
    public void Mp_on_audience_A_does_not_receive_hp_after_hp_on_audience_B()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int entity = 11;

        fanout.Begin();
        bridge.FanoutStatusUpdate([1], Msg(entity, (Mp, 5)));
        bridge.FanoutStatusUpdate([2], Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate([1], Msg(entity, (Mp, 4)));
        fanout.Seal();
        fanout.Drain();

        var toA = StatusLinesFor(rec.Sent, 1, entity);
        Assert.Single(toA);
        Assert.Contains("11=4", toA[0]);
        Assert.DoesNotContain("9=", toA[0]);
    }

    [Fact]
    public void Deferred_target_hp_after_hit_and_mp_only_does_not_inject_hp_before_deferred_update()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int watcher = 1;
        const int entity = 6;

        fanout.Begin();
        bridge.FanoutAttackStance([watcher], entity, 1u, true);
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Mp, 8)));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 55)));
        fanout.Seal();
        fanout.Drain();

        int stance = rec.Sent.FindIndex(s => s.StartsWith("stance", StringComparison.Ordinal));
        int mp = rec.Sent.FindIndex(s => s.Contains($"[{watcher}] {entity} 11="));
        int hp = rec.Sent.FindIndex(s => s.Contains($"[{watcher}] {entity} 9="));
        Assert.True(stance >= 0);
        Assert.True(mp >= 0);
        Assert.True(hp >= 0);
        Assert.True(stance < mp && mp < hp);
        Assert.DoesNotContain("9=", rec.Sent[mp]);
    }

    /// <summary>
    /// Melee hit fan-out: attacker's pre-hit CurHp stays on its audience until the deferred delivery; outsiders get
    /// CurHp immediately; an MP-only self update in between must not leak outsiders' CurHp to the attacker.
    /// </summary>
    [Fact]
    public void Deferred_target_hp_melee_split_audiences_no_premature_hp_leak()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int attacker = 1;
        const int other = 2;
        const int target = 6;

        fanout.Begin();
        bridge.FanoutAttackStance([attacker, other], target, 1u, true);
        bridge.FanoutStatusUpdate([attacker], Msg(target, (Hp, 80)));
        bridge.FanoutStatusUpdate([other], Msg(target, (Hp, 30)));
        bridge.FanoutStatusUpdate([attacker], Msg(target, (Mp, 5)));
        bridge.FanoutStatusUpdate([attacker], Msg(target, (Hp, 30)));
        fanout.Seal();
        fanout.Drain();

        var attackerLines = StatusLinesFor(rec.Sent, attacker, target);
        Assert.Equal(3, attackerLines.Count);
        Assert.Contains("9=80", attackerLines[0]);
        Assert.Contains("11=5", attackerLines[1]);
        Assert.DoesNotContain("9=", attackerLines[1]);
        Assert.Contains("9=30", attackerLines[2]);
        Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, attacker, target));

        var otherLines = StatusLinesFor(rec.Sent, other, target);
        Assert.Single(otherLines);
        Assert.Contains("9=30", otherLines[0]);
        Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, other, target));
    }

    [Theory]
    [InlineData(new[] { 1 }, new[] { 1, 2 }, new[] { 1 }, 30, 30)]
    [InlineData(new[] { 1, 2 }, new[] { 1 }, new[] { 1, 2 }, 30, 80)]
    public void Mp_coalesce_does_not_rollback_or_leak_hp_across_watchers(
        int[] first, int[] second, int[] third, int expectedHpWatcher1, int expectedHpWatcher2)
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int entity = 9;

        fanout.Begin();
        bridge.FanoutStatusUpdate(first, Msg(entity, (Hp, 80)));
        bridge.FanoutStatusUpdate(second, Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate(third, Msg(entity, (Mp, 4)));
        fanout.Seal();
        fanout.Drain();

        Assert.Equal(expectedHpWatcher1, FinalCurHpForWatcher(rec.Sent, 1, entity));
        Assert.Equal(expectedHpWatcher2, FinalCurHpForWatcher(rec.Sent, 2, entity));
    }

    [Fact]
    public void TryMerge_refuses_mp_when_superseded_hp_is_stale_vs_authoritative()
    {
        var older = Msg(1, (Hp, 80));
        var newer = Msg(1, (Mp, 5));
        var tracker = new Dictionary<int, StatusUpdateMerge.AuthoritativeHp>();
        StatusUpdateMerge.NotePublished(older, tracker);
        StatusUpdateMerge.NotePublished(Msg(1, (Hp, 30)), tracker);
        var authoritative = StatusUpdateMerge.TryGetLatest(1, tracker);
        Assert.False(OutboxingWorldEventPublisher.TryMergeStatus(older, newer, authoritative, out _));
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

        var toWatcher = StatusLinesFor(rec.Sent, watcher, entity);
        Assert.Equal(2, toWatcher.Count);
        Assert.Contains("9=90", toWatcher[0]);
        Assert.Contains("skillcost", toWatcher[0]);
        Assert.Contains("9=70", toWatcher[1]);
        Assert.DoesNotContain("skillcost", toWatcher[1]);
    }

    [Fact]
    public void Two_skill_cost_hp_updates_merge_with_flag_true()
    {
        var merged = Merge(Msg(1, (Hp, 90), skillCost: true), Msg(1, (Hp, 88), skillCost: true));
        Assert.True(merged.HpIsSkillCost);
        Assert.Equal(88, Attr(merged, Hp));
    }

    [Fact]
    public void Heal_between_two_hits_on_same_audience_coalesces_to_newest_hp()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int watcher = 1;
        const int entity = 12;

        fanout.Begin();
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 80)));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 95)));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 40)));
        fanout.Seal();
        fanout.Drain();

        var lines = StatusLinesFor(rec.Sent, watcher, entity);
        var update = Assert.Single(lines);
        Assert.Contains("9=40", update);
        Assert.Equal(40, FinalCurHpForWatcher(rec.Sent, watcher, entity));
    }

    [Fact]
    public void Cur_hp_only_merge_keeps_max_hp_from_older_frame()
    {
        var older = Msg(1, skillCost: false, (Hp, 80), (MaxHp, 100));
        var newer = Msg(1, (Hp, 95));
        var merged = Merge(older, newer);
        Assert.Equal(95, Attr(merged, Hp));
        Assert.Equal(100, Attr(merged, MaxHp));
    }

    [Fact]
    public void Vital_pair_sent_together_uses_newest_both_values()
    {
        var older = Msg(1, skillCost: false, (Hp, 80), (MaxHp, 100));
        var newer = Msg(1, skillCost: false, (Hp, 40), (MaxHp, 120));
        var merged = Merge(older, newer);
        Assert.Equal(40, Attr(merged, Hp));
        Assert.Equal(120, Attr(merged, MaxHp));
    }

    [Fact]
    public void Mp_only_merge_keeps_other_vitals_from_older_frame()
    {
        var older = Msg(1, skillCost: false, (Mp, 50), (MaxMp, 100), (Cp, 20), (MaxCp, 40));
        var newer = Msg(1, (Mp, 55));
        var merged = Merge(older, newer);
        Assert.Equal(55, Attr(merged, Mp));
        Assert.Equal(100, Attr(merged, MaxMp));
        Assert.Equal(20, Attr(merged, Cp));
        Assert.Equal(40, Attr(merged, MaxCp));
    }

    [Fact]
    public void Max_hp_only_after_cur_hp_on_batch_keeps_both_values()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int watcher = 1;
        const int entity = 14;

        fanout.Begin();
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate([watcher], Msg(entity, (MaxHp, 120)));
        fanout.Seal();
        fanout.Drain();

        var update = Assert.Single(StatusLinesFor(rec.Sent, watcher, entity));
        Assert.Contains("9=30", update);
        Assert.Contains("10=120", update);
    }

    [Fact]
    public void Overlapping_audiences_each_receive_exact_fields_on_mp_followup()
    {
        var (bridge, rec, fanout) = WorldFanoutOutboxTests.Outbox();
        const int entity = 13;

        fanout.Begin();
        bridge.FanoutStatusUpdate([1, 2], Msg(entity, (Hp, 80)));
        bridge.FanoutStatusUpdate([1], Msg(entity, (Hp, 30)));
        bridge.FanoutStatusUpdate([1, 2], Msg(entity, (Mp, 50)));
        fanout.Seal();
        fanout.Drain();

        var toOne = StatusLinesFor(rec.Sent, 1, entity);
        Assert.Equal(3, toOne.Count);
        Assert.Contains("9=80", toOne[0]);
        Assert.Contains("9=30", toOne[1]);
        Assert.Contains("11=50", toOne[2]);
        Assert.DoesNotContain("9=", toOne[2]);
        Assert.Equal(30, FinalCurHpForWatcher(rec.Sent, 1, entity));

        var toTwo = StatusLinesFor(rec.Sent, 2, entity);
        Assert.Equal(2, toTwo.Count);
        Assert.Contains("9=80", toTwo[0]);
        Assert.Contains("11=50", toTwo[1]);
        Assert.DoesNotContain("9=30", toTwo[1]);
        Assert.Equal(80, FinalCurHpForWatcher(rec.Sent, 2, entity));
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

    static StatusUpdateMsg Msg(int objectId, (int Id, int Value) attribute, bool skillCost = false) =>
        Msg(objectId, skillCost, attribute);

    static StatusUpdateMsg Msg(int objectId, bool skillCost, params (int Id, int Value)[] attributes) => new()
    {
        ObjectId = objectId,
        WireGeneration = 1,
        AttributeIds = attributes.Select(a => a.Id).ToArray(),
        Values = attributes.Select(a => a.Value).ToArray(),
        HpIsSkillCost = skillCost
    };

    [Fact]
    public void TryMerge_refuses_different_wire_generations_same_object_id()
    {
        var older = new StatusUpdateMsg
        {
            ObjectId = 7,
            WireGeneration = 1,
            AttributeIds = [Hp],
            Values = [40]
        };
        var newer = new StatusUpdateMsg
        {
            ObjectId = 7,
            WireGeneration = 2,
            AttributeIds = [Hp],
            Values = [30]
        };
        Assert.False(StatusUpdateMerge.TryMerge(older, newer, authoritativeBeforeLatest: null, out _));
    }

    static int Attr(StatusUpdateMsg msg, int id)
    {
        int index = Array.IndexOf(msg.AttributeIds, id);
        Assert.True(index >= 0);
        return msg.Values[index];
    }

    static List<string> StatusLinesFor(List<string> sent, int watcher, int entity) =>
        sent.Where(line => line.StartsWith('[') && TryParseStatusLine(line, out int[] aud, out int objectId, out _) &&
                           objectId == entity && aud.Contains(watcher)).ToList();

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
        string trimmed = line.Replace(" skillcost", "");
        int endAudience = trimmed.IndexOf(']');
        if (endAudience < 1 || trimmed[0] != '[')
            return false;
        audience = trimmed[1..endAudience].Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(int.Parse).ToArray();
        string rest = trimmed[(endAudience + 2)..];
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
}