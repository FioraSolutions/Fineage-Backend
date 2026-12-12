using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1189: a stat recalculation that changes what the remote spawn row carries (PAtkSpd) reaches the watchers, not only the
/// owner. Mobius <c>Creature.broadcastModifiedStats</c> (Creature.java:3780-3830) announces a changed attack speed to the
/// knownlist; the Fineage wire carries it in CharInfo. Run speed already has its own frame; nothing re-sent PAtkSpd.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetCharInfoStatSyncTests
{
    const int HasteForBeginners = 1086; // Haste: pAtkSpd x1.15
    const int Might = 1068;             // pAtk only

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Attacker, BenchPlayer Watcher)> OpenAsync()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(clock: () => clock.Now);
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

    static bool Apply(WorldBench bench, BenchPlayer target, int skillId)
    {
        var template = bench.Game.Skills.Find(skillId);
        Assert.NotNull(template);
        Assert.True(template!.TryLevelData(1, out var level));
        return bench.World.ApplyAbnormalFromSkillForTest(template, level, target.Player);
    }

    [Fact]
    public async Task Attack_speed_buff_and_its_expiry_reach_knownlist_watchers_as_char_info()
    {
        var (bench, clock, attacker, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(attacker.Player).PAtkSpd;

        Assert.True(Apply(bench, attacker, HasteForBeginners));

        int buffed = bench.World.PlayerStats(attacker.Player).PAtkSpd;
        Assert.True(buffed > before);
        Assert.True(CharInfoReached(bench, watcher, attacker), "Haste changed PAtkSpd but no CharInfo reached the watcher");

        // The recorder bridge builds no frame; the net layer would have encoded the CharInfo with the buffed PAtkSpd,
        // which is the value peers now hold.
        Assert.Equal(buffed, bench.World.PeerVisiblePAtkSpd(attacker.Player));
        bench.Rec.Calls.Clear();
        var template = bench.Game.Skills.Find(HasteForBeginners)!;
        clock.Now = clock.Now.AddSeconds(template.AbnormalTimeSeconds + 5);
        await bench.World.RunAbnormalTickAsync(default);
        Assert.Equal(before, bench.World.PlayerStats(attacker.Player).PAtkSpd);
        Assert.True(CharInfoReached(bench, watcher, attacker), "Haste expired but the watcher keeps the buffed PAtkSpd");
    }

    [Fact]
    public async Task A_buff_that_does_not_touch_the_spawn_row_sends_no_char_info()
    {
        var (bench, _, attacker, watcher) = await OpenAsync();

        Assert.True(Apply(bench, attacker, Might));

        Assert.False(CharInfoReached(bench, watcher, attacker));
    }
}
