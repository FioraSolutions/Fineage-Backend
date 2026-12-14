using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1230: attack/cast speed changes reach knownlist watchers through the single stat-change broadcast —
/// Mobius <c>Creature.broadcastModifiedStats</c> (Creature.java:3660-3755): POWER_ATTACK_SPEED →
/// <c>StatusUpdate ATK_SPD</c> (0x12), MAGIC_ATTACK_SPEED → <c>StatusUpdate CAST_SPD</c> (0x18), no pawn
/// recreation; MOVE_SPEED → full info broadcast. Changes inside one 100 ms window coalesce into one
/// broadcast (Mobius batches a whole func list per call; Fineage coalesces across calls on world ticks).
/// Driven through the real entries already used by benches (skill application, abnormal/tick expiry);
/// no new test hooks.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetSpeedSyncTests
{
    const int Haste = 1086;        // pAtkSpd x1.15 (Haste for Beginners)
    const int Shield = 4323;       // pDef only (Shield for Beginners)
    const int Might = 1068;        // pAtk only

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Subject, BenchPlayer Watcher)> OpenAsync()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(clock: () => clock.Now);
        var subject = await bench.EnterAsync("subject", "Subject", clearRecorder: false);
        var watcher = await bench.EnterAsync("eyes", "Eyes", x: 46145, clearRecorder: false);
        bench.World.PeerVisiblePAtkSpd(subject.Player); // watchers hold the current spawn-row values
        bench.World.PeerVisibleMAtkSpd(subject.Player);
        bench.Rec.Calls.Clear();
        return (bench, clock, subject, watcher);
    }

    static bool Apply(WorldBench bench, BenchPlayer target, int skillId)
    {
        var template = bench.Game.Skills.Find(skillId);
        Assert.NotNull(template);
        Assert.True(template!.TryLevelData(1, out var level));
        return bench.World.ApplyAbnormalFromSkillForTest(template, level, target.Player);
    }

    static List<StatusUpdateMsg> StatusUpdatesTo(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Where(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId))
            .Select(a => (StatusUpdateMsg)a[1]!)
            .Where(m => m.ObjectId == subject.ObjectId)
            .ToList();

    static int CharInfosTo(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutCharInfo))
            .Count(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId) && (int)a[1]! == subject.ObjectId);

    static bool HasAttr(StatusUpdateMsg m, int attr, int value) =>
        m.AttributeIds.Zip(m.Values).Any(p => p.First == attr && p.Second == value);

    [Fact]
    public async Task Haste_reaches_watcher_as_ATK_SPD_status_update_not_char_info()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;

        Assert.True(Apply(bench, subject, Haste));
        int buffed = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(buffed > before);
        clock.Now = clock.Now.AddMilliseconds(101); // close the 100 ms coalescing window
        await bench.World.RunAbnormalTickAsync(default);

        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.Contains(updates, m => HasAttr(m, 0x12, buffed)); // ATK_SPD = Mobius StatusUpdate 0x12
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));   // no spawn-row rebuild for a speed change
    }

    [Fact]
    public async Task Haste_expiry_reaches_watcher_as_ATK_SPD_status_update()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(Apply(bench, subject, Haste));
        clock.Now = clock.Now.AddMilliseconds(101); // flush the buffed speed first, as live ticks would
        await bench.World.RunAbnormalTickAsync(default);
        bench.Rec.Calls.Clear();

        var template = bench.Game.Skills.Find(Haste)!;
        clock.Now = clock.Now.AddSeconds(template.AbnormalTimeSeconds + 5);
        await bench.World.RunAbnormalTickAsync(default); // expiry marks dirty; window still open
        clock.Now = clock.Now.AddMilliseconds(101);
        await bench.World.RunAbnormalTickAsync(default); // window closed -> one ATK_SPD broadcast

        Assert.Equal(before, bench.World.PlayerStats(subject.Player).PAtkSpd);
        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.Contains(updates, m => HasAttr(m, 0x12, before));
    }

    [Fact]
    public async Task Caster_buff_reaches_watcher_as_CAST_SPD_status_update()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).MAtkSpd;

        // Chant of Victory (1363): mAtkSpd x1.2 (and pAtkSpd x1.2) — the caster twin of Haste.
        Assert.True(Apply(bench, subject, 1363));
        clock.Now = clock.Now.AddMilliseconds(101); // close the 100 ms coalescing window
        await bench.World.RunAbnormalTickAsync(default);
        int buffed = bench.World.PlayerStats(subject.Player).MAtkSpd;

        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.True(buffed != before, "Chant of Victory must change MAtkSpd for this test to mean anything");
        Assert.Contains(updates, m => HasAttr(m, 0x18, buffed)); // CAST_SPD = Mobius StatusUpdate 0x18
    }

    [Fact]
    public async Task Five_speed_buffs_in_one_window_coalesce_into_one_broadcast()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();

        for (int i = 0; i < 5; i++)
            Assert.True(Apply(bench, subject, Haste));

        // Still inside the 100 ms window: nothing broadcast yet.
        Assert.Empty(StatusUpdatesTo(bench, watcher, subject));
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));

        clock.Now = clock.Now.AddMilliseconds(101);
        await bench.World.RunAbnormalTickAsync(default);

        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.Single(updates.Where(m => m.AttributeIds.Contains(0x12)));
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));
    }

    [Theory]
    [InlineData(Shield)]
    [InlineData(Might)]
    public async Task Buff_that_does_not_touch_any_speed_sends_no_speed_update(int skillId)
    {
        var (bench, _, subject, watcher) = await OpenAsync();

        Assert.True(Apply(bench, subject, skillId));

        Assert.DoesNotContain(StatusUpdatesTo(bench, watcher, subject),
            m => m.AttributeIds.Contains(0x12) || m.AttributeIds.Contains(0x18));
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));
    }
}
