using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1189 / #1230: a stat recalculation that changes PAtkSpd reaches the watchers, not only the owner.
/// Mobius <c>Creature.broadcastModifiedStats</c> (Creature.java:3660-3755) announces it as a StatusUpdate
/// ATK_SPD (0x12) without rebuilding the spawn row, so the Fineage wire does the same since #1230 —
/// the CharInfo rebuild no longer carries speed changes. Run speed keeps its own frame.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetCharInfoStatSyncTests
{
    const int HasteForBeginners = 1086; // Haste: pAtkSpd x1.15
    const int Might = 1068;             // pAtk only

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Attacker, BenchPlayer Watcher)> OpenAsync()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now);
        var attacker = await bench.EnterAsync("attacker", "Attacker", clearRecorder: false);
        var watcher = await bench.EnterAsync("eyes", "Eyes", x: 46145, clearRecorder: false);
        // The watcher was handed the attacker's spawn row at its current PAtkSpd, exactly as the net layer does.
        bench.World.PeerVisiblePAtkSpd(attacker.Player);
        bench.Rec.Calls.Clear();
        return (bench, clock, attacker, watcher);
    }

    static bool CharInfoReached(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutCharInfo))
            .Any(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId) && (int)a[1]! == subject.ObjectId);

    static bool AtkSpdReached(WorldBench bench, BenchPlayer watcher, BenchPlayer subject, int value) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Where(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId))
            .Select(a => (Fineage.Protocol.StatusUpdateMsg)a[1]!)
            .Where(m => m.ObjectId == subject.ObjectId)
            .Any(m => m.AttributeIds.Zip(m.Values).Any(p => p.First == 0x12 && p.Second == value));

    static bool Apply(WorldBench bench, BenchPlayer target, int skillId)
    {
        var template = bench.Game.Skills.Find(skillId);
        Assert.NotNull(template);
        Assert.True(template!.TryLevelData(1, out var level));
        return bench.World.ApplyAbnormalFromSkillForTest(template, level, target.Player);
    }

    [Fact]
    public async Task Attack_speed_buff_and_its_expiry_reach_knownlist_watchers_as_status_update()
    {
        var (bench, clock, attacker, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(attacker.Player).PAtkSpd;

        Assert.True(Apply(bench, attacker, HasteForBeginners));
        clock.Now = clock.Now.AddMilliseconds(101); // #1230: close the coalescing window
        await bench.World.RunAbnormalTickAsync(default);

        int buffed = bench.World.PlayerStats(attacker.Player).PAtkSpd;
        Assert.True(buffed > before);
        Assert.True(AtkSpdReached(bench, watcher, attacker, buffed), "Haste changed PAtkSpd but no ATK_SPD StatusUpdate reached the watcher");
        Assert.False(CharInfoReached(bench, watcher, attacker), "A speed change must not rebuild the remote pawn via CharInfo (#1230)");

        // The recorder bridge builds no frame; PeerPAtkSpd is what the next spawn row would carry.
        Assert.Equal(buffed, bench.World.PeerVisiblePAtkSpd(attacker.Player));
        bench.Rec.Calls.Clear();
        var template = bench.Game.Skills.Find(HasteForBeginners)!;
        clock.Now = clock.Now.AddSeconds(template.AbnormalTimeSeconds + 5);
        await bench.World.RunAbnormalTickAsync(default); // expiry marks dirty
        clock.Now = clock.Now.AddMilliseconds(101);
        await bench.World.RunAbnormalTickAsync(default); // window closed -> flush
        Assert.Equal(before, bench.World.PlayerStats(attacker.Player).PAtkSpd);
        Assert.True(AtkSpdReached(bench, watcher, attacker, before), "Haste expired but the watcher keeps the buffed PAtkSpd");
    }

    [Fact]
    public async Task A_buff_that_does_not_touch_attack_speed_sends_no_speed_update()
    {
        var (bench, clock, attacker, watcher) = await OpenAsync();

        Assert.True(Apply(bench, attacker, Might));
        clock.Now = clock.Now.AddMilliseconds(101);
        await bench.World.RunAbnormalTickAsync(default);

        Assert.False(CharInfoReached(bench, watcher, attacker));
        Assert.False(AtkSpdReached(bench, watcher, attacker, bench.World.PlayerStats(attacker.Player).PAtkSpd));
    }
}
