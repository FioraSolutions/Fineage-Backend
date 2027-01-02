using Fineage.Game.AntiBot;
using Xunit;

namespace Fineage.Game.Tests.AntiBot;

public sealed class BotSuspicionScorerTests
{
    const string Subnet = "v4net:192.168.1.0";

    static BotSuspicionSessionContext Ctx(int objectId, string account) =>
        new(objectId, account, $"v4:192.168.1.{objectId % 250}", Subnet);

    [Fact]
    public void Human_jittered_cadence_stays_below_20_without_tags()
    {
        var hub = new BotSuspicionTelemetryHub();
        var random = new Random(42);
        long t = 1_000_000;
        hub.OnSessionEnter(Ctx(1001, "human"), t);
        for (int i = 0; i < 18; i++)
        {
            t += random.Next(900, 2400);
            hub.RecordMove(Ctx(1001, "human"), 80_000 + random.Next(-3, 4) * 400, 140_000, t);
            t += random.Next(400, 1200);
            hub.RecordAction(Ctx(1001, "human"), BotSuspicionActionKind.Attack, t);
        }

        BotSuspicionScore score = hub.ScoreCharacter(1001, t);
        Assert.True(score.Total < 20);
        Assert.Empty(score.Reasons);
    }

    [Fact]
    public void Robotic_cadence_and_instant_respawn_tags_elevate_score()
    {
        var hub = new BotSuspicionTelemetryHub();
        long t = 2_000_000;
        var ctx = Ctx(2002, "bot");
        hub.OnSessionEnter(ctx, t);
        int mobId = 90_001;
        for (int i = 0; i < 16; i++)
        {
            t += 1200;
            hub.RecordMobSpawned(mobId + i, t);
            hub.RecordAction(ctx, BotSuspicionActionKind.Attack, t, mobId + i);
        }

        BotSuspicionScore score = hub.ScoreCharacter(2002, t);
        Assert.True(score.Total >= 60);
        Assert.Contains(score.Reasons, r => r.Id == "robotic_cadence");
        Assert.Contains(score.Reasons, r => r.Id == "instant_respawn");
    }

    [Fact]
    public void Marathon_session_without_break_adds_marathon_tag()
    {
        var hub = new BotSuspicionTelemetryHub();
        long sessionStart = 10_000_000;
        long now = sessionStart + BotSuspicionCharacterTelemetry.MarathonActiveMilliseconds + 1;
        var ctx = Ctx(3003, "grinder");
        hub.OnSessionEnter(ctx, sessionStart);
        long actionAt = sessionStart;
        for (int i = 0; i < 14; i++)
        {
            actionAt += 120_000;
            hub.RecordAction(ctx, BotSuspicionActionKind.Attack, actionAt);
        }

        BotSuspicionScore score = hub.ScoreCharacter(3003, now);
        Assert.Contains(score.Reasons, r => r.Id == "marathon_session");
    }

    [Fact]
    public void Synchronized_multibox_actions_add_multibox_tag()
    {
        var hub = new BotSuspicionTelemetryHub();
        long t = 3_000_000;
        hub.OnSessionEnter(Ctx(4001, "box-a"), t);
        hub.OnSessionEnter(Ctx(4002, "box-b"), t);
        for (int i = 0; i < 4; i++)
        {
            long at = t + i * 5_000;
            hub.RecordAction(Ctx(4001, "box-a"), BotSuspicionActionKind.Skill, at);
            hub.RecordAction(Ctx(4002, "box-b"), BotSuspicionActionKind.Skill, at + 10);
        }

        BotSuspicionScore score = hub.ScoreCharacter(4001, t + 20_000);
        Assert.Contains(score.Reasons, r => r.Id == "multibox_sync");
    }

    [Fact]
    public void Path_loop_bot_adds_path_loop_tag()
    {
        var hub = new BotSuspicionTelemetryHub();
        long t = 4_000_000;
        var ctx = Ctx(5005, "looper");
        hub.OnSessionEnter(ctx, t);
        (int x, int y)[] cells =
        [
            (81_000, 142_000),
            (81_500, 142_500),
            (82_000, 143_000),
            (81_500, 143_500),
        ];
        for (int loop = 0; loop < 8; loop++)
        {
            foreach ((int x, int y) in cells)
            {
                t += 1000;
                hub.RecordMove(ctx, x, y, t);
                t += 1000;
                hub.RecordAction(ctx, BotSuspicionActionKind.Attack, t);
            }
        }

        BotSuspicionScore score = hub.ScoreCharacter(5005, t);
        Assert.Contains(score.Reasons, r => r.Id == "path_loop");
    }

    [Fact]
    public void Disconnect_removes_tracked_character_and_snapshots()
    {
        var hub = new BotSuspicionTelemetryHub();
        long t = 5_000_000;
        var ctx = Ctx(6006, "leaver");
        hub.OnSessionEnter(ctx, t);
        for (int i = 0; i < 16; i++)
        {
            t += 1200;
            hub.RecordAction(ctx, BotSuspicionActionKind.Attack, t);
        }

        Assert.Equal(1, hub.TrackedCharacterCount);
        hub.OnSessionLeave(6006);
        Assert.Equal(0, hub.TrackedCharacterCount);
        IReadOnlyList<BotSuspicionSnapshot> flagged = hub.GetFlaggedSnapshots(20, 10, t);
        Assert.Empty(flagged);
    }

    [Fact]
    public void GetFlaggedSnapshots_returns_top_accounts_by_score()
    {
        var hub = new BotSuspicionTelemetryHub();
        long t = 6_000_000;
        foreach (int id in new[] { 7001, 7002 })
        {
            var ctx = Ctx(id, $"acct{id}");
            hub.OnSessionEnter(ctx, t);
            for (int i = 0; i < 16; i++)
            {
                t += 1200;
                hub.RecordAction(ctx, BotSuspicionActionKind.Attack, t);
            }
        }

        IReadOnlyList<BotSuspicionSnapshot> flagged = hub.GetFlaggedSnapshots(20, 1, t);
        Assert.Single(flagged);
        Assert.True(flagged[0].Score >= 20);
    }
}