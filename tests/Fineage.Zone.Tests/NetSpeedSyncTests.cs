using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1230: attack/cast speed changes reach knownlist watchers through the single stat-change broadcast —
/// Mobius <c>Creature.broadcastModifiedStats</c> (Creature.java:3780-3830): POWER_ATTACK_SPEED →
/// <c>StatusUpdate ATK_SPD</c> (0x12), MAGIC_ATTACK_SPEED → <c>StatusUpdate CAST_SPD</c> (0x18), no pawn
/// recreation; MOVE_SPEED → full info broadcast. Driven through the real cast entry
/// (<c>TrySkillUseAsync</c> on self, completed by world ticks) and tick-driven expiry — no
/// <c>ApplyAbnormalFromSkillForTest</c>. Coalescing is per world step (Mobius has no delay): marks made in
/// one tick flush once at that tick's end; the next tick's source flushes again.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetSpeedSyncTests
{
    const int Haste = 1086;              // pAtkSpd x1.15
    const int Shield = 4323;             // pDef only (Shield for Beginners)
    const int Might = 1068;              // pAtk only
    const int ArcaneAgility = 338;       // mAtkSpd x1.2, SELF — Chant of Victory (1363) is PARTY and needs a party

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Subject, BenchPlayer Watcher)> OpenAsync()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(clock: () => clock.Now);
        var subject = await bench.EnterAsync("subject", "Subject", clearRecorder: false);
        var watcher = await bench.EnterAsync("eyes", "Eyes", x: 46145, clearRecorder: false);
        subject.Player.MaxMp = subject.Player.CurMp = 100_000; // starter MP cannot pay for these casts
        // Watchers hold the current spawn-row speeds, exactly as the net layer seeds them.
        bench.World.PeerVisiblePAtkSpd(subject.Player);
        bench.World.PeerVisibleMAtkSpd(subject.Player);
        bench.Rec.Calls.Clear();
        return (bench, clock, subject, watcher);
    }

    /// <summary>Real cast on self: teach the skill, request the cast, step the REAL scheduler until it lands.</summary>
    static async Task CastOnSelfAsync(WorldBench bench, MutableClock clock, BenchPlayer caster, int skillId)
    {
        caster.Player.KnownSkills[skillId] = 1;
        caster.Player.CurMp = caster.Player.MaxMp = 100_000; // casts drain the starter pool
        caster.Player.SkillReuseUntilMs.Clear();
        Assert.Null(await bench.World.TrySkillUseAsync(caster.Session, skillId, caster.ObjectId, CancellationToken.None));
        long deadline = clock.Now.ToUnixTimeMilliseconds() + 120_000;
        while (!caster.Player.Abnormals.Any(a => a.Id == skillId))
        {
            Assert.True(clock.Now.ToUnixTimeMilliseconds() < deadline, $"cast of {skillId} never landed");
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulationRawForTests(); // full scheduler step: cast-complete + abnormals + stat-broadcast
            bench.World.WaitForFanoutIdle();
        }

        Assert.Contains(caster.Player.Abnormals, a => a.Id == skillId);
        // The stat-broadcast flush is a slow stage (every 15 steps): run a few full steps so it drains.
        for (int i = 0; i < 16; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulationRawForTests();
        }

        bench.World.WaitForFanoutIdle();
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

    static List<StatusUpdateMsg> SpeedUpdatesTo(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        StatusUpdatesTo(bench, watcher, subject)
            .Where(m => m.AttributeIds.Contains(0x12) || m.AttributeIds.Contains(0x18)).ToList();

    [Fact]
    public async Task Haste_reaches_watcher_as_ATK_SPD_status_update_not_char_info()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;

        await CastOnSelfAsync(bench, clock, subject, Haste);
        int buffed = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(buffed > before);

        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.Contains(updates, m => HasAttr(m, 0x12, buffed)); // ATK_SPD = Mobius StatusUpdate 0x12
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));   // no spawn-row rebuild for a speed change
    }

    [Fact]
    public async Task Haste_expiry_reaches_watcher_as_ATK_SPD_status_update()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;
        await CastOnSelfAsync(bench, clock, subject, Haste);
        bench.Rec.Calls.Clear();

        var template = bench.Game.Skills.Find(Haste)!;
        clock.Now = clock.Now.AddSeconds(template.AbnormalTimeSeconds + 5);
        await bench.World.RunAbnormalTickAsync(default); // expiry on the tick flushes the reverted speed

        Assert.Equal(before, bench.World.PlayerStats(subject.Player).PAtkSpd);
        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.Contains(updates, m => HasAttr(m, 0x12, before));
    }

    [Fact]
    public async Task Caster_buff_reaches_watcher_as_CAST_SPD_status_update()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();
        int before = bench.World.PlayerStats(subject.Player).MAtkSpd;

        // Arcane Agility (338): mAtkSpd x1.2, SELF — the caster twin of Haste.
        await CastOnSelfAsync(bench, clock, subject, ArcaneAgility);
        int buffed = bench.World.PlayerStats(subject.Player).MAtkSpd;

        var updates = StatusUpdatesTo(bench, watcher, subject);
        Assert.True(buffed != before, "Arcane Agility must change MAtkSpd for this test to mean anything");
        Assert.Contains(updates, m => HasAttr(m, 0x18, buffed)); // CAST_SPD = Mobius StatusUpdate 0x18
    }

    [Fact]
    public async Task Five_speed_sources_in_one_tick_coalesce_into_one_broadcast_next_tick_another()
    {
        var (bench, clock, subject, watcher) = await OpenAsync();

        // Phase A: one buff in one tick -> exactly one broadcast.
        await CastOnSelfAsync(bench, clock, subject, Haste);
        Assert.Single(SpeedUpdatesTo(bench, watcher, subject));
        bench.Rec.Calls.Clear();

        // Phase B: FIVE speed sources with no scheduler step between them: request a cast (lands in the next
        // step) and toggle the equipped weapon four times through the real item-use entry (each PublishGear
        // marks the subject dirty). The next step's end-of-step flush (stat-broadcast stage after abnormals)
        // must emit exactly ONE StatusUpdate for all five.
        var weapon = subject.Player.Inventory!.Items.First(i => i.IsEquipped && i.Template.Kind == Fineage.Game.ItemKind.Weapon) is { } w
            ? w
            : subject.Player.Inventory!.Items.First(i => i.Template.Kind == Fineage.Game.ItemKind.Weapon);
        subject.Player.KnownSkills[ArcaneAgility] = 1;
        subject.Player.SkillReuseUntilMs.Clear();
        subject.Player.CurMp = subject.Player.MaxMp = 100_000;
        Assert.Null(await bench.World.TrySkillUseAsync(subject.Session, ArcaneAgility, subject.ObjectId, CancellationToken.None));
        for (int i = 0; i < 4; i++)
        {
            // Each Use() toggles equip<->unequip of the weapon through TryUseItem (real entry, PublishGear).
            Assert.Null(await subject.Use(weapon.ObjectId));
        }

        long deadline = clock.Now.ToUnixTimeMilliseconds() + 120_000;
        while (!subject.Player.Abnormals.Any(a => a.Id == ArcaneAgility))
        {
            Assert.True(clock.Now.ToUnixTimeMilliseconds() < deadline, "cast of Arcane Agility never landed");
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulationRawForTests();
            bench.World.WaitForFanoutIdle();
        }

        for (int i = 0; i < 16; i++) // let the slow stat-broadcast stage drain this step's marks
        {
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulationRawForTests();
        }

        bench.World.WaitForFanoutIdle();
        var updates = SpeedUpdatesTo(bench, watcher, subject);
        // (CharInfo fanout from the gear toggles is the pre-existing PublishGear behaviour, not this path.)
        Assert.Single(updates);

        // Phase C: a source in a later step -> exactly one more broadcast. Haste is still live from phase A;
        // expire it by clock jump + abnormal tick, flush, then re-cast.
        bench.Rec.Calls.Clear();
        clock.Now = clock.Now.AddSeconds(bench.Game.Skills.Find(Haste)!.AbnormalTimeSeconds + 3600);
        await bench.World.RunAbnormalTickAsync(default);
        for (int i = 0; i < 16; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulationRawForTests();
        }

        bench.World.WaitForFanoutIdle();
        bench.Rec.Calls.Clear();
        await CastOnSelfAsync(bench, clock, subject, Haste);
        Assert.Single(SpeedUpdatesTo(bench, watcher, subject));
    }

    [Theory]
    [InlineData(Shield)]
    [InlineData(Might)]
    public async Task Buff_that_does_not_touch_any_speed_sends_no_speed_update(int skillId)
    {
        var (bench, clock, subject, watcher) = await OpenAsync();

        await CastOnSelfAsync(bench, clock, subject, skillId);

        Assert.Empty(SpeedUpdatesTo(bench, watcher, subject));
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));
    }
}
