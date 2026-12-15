using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1230 follow-up: every source that can move a peer-visible speed must reach the knownlist as a
/// <c>StatusUpdate</c> ATK_SPD (0x12) / CAST_SPD (0x18), the way Mobius
/// <c>Creature.broadcastModifiedStats</c> (Creature.java:3660-3712) does from every
/// <c>addStatFuncs</c> (<c>:3482-3490</c>) / <c>removeStatFuncs</c> (<c>:3573-3582</c>) /
/// <c>removeStatsOwner</c> (<c>:3609-3656</c>) call — not only from an abnormal and not by rebuilding the pawn.
/// <para>
/// The sources below change the passive fold with no abnormal in the same act: a tree passive bought from a
/// trainer (<c>TryAcquireSkillAsync</c> → <c>RefreshKnownSkills</c>) and the death-penalty level leaving through a
/// real Scroll: Recovery (<c>TryUseItemAsync</c> → the <c>recovery</c> effect drops skill 5076). Both move
/// PAtkSpd/MAtkSpd through <c>PlayerStatMods</c>; Mobius announces them because the func list itself changed.
/// </para>
/// <para>
/// Real entries only — a trainer purchase and an item use: no test-only world hook and no reflection. The tests
/// read the live stat line and the recorded fan-out.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetStatBroadcastSourceTests
{
    /// <summary>Human Wizard (class 11): Fast Spell Casting 228 lvl 1 is an NPC row at level 25, 5500 SP.</summary>
    const int Wizard = 11;
    const int FastSpellCasting = 228;
    const int FastSpellCastingLearnLevel = 25;
    const int FastSpellCastingSp = 5_500;

    /// <summary>Human Rogue (class 7): Boost Attack Speed 168 lvl 1 is an NPC row at level 36, 31000 SP.</summary>
    const int Rogue = 7;
    const int BoostAttackSpeed = 168;
    const int BoostAttackSpeedLearnLevel = 36;
    const int BoostAttackSpeedSp = 31_000;

    /// <summary>Scroll: Recovery (No Grade) — Mobius <c>EffectRecovery</c> on <c>Scroll: Recovery</c>.</summary>
    const int ScrollOfRecovery = 8594;

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Subject, BenchPlayer Watcher)> OpenAsync(
        int classId, int level)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        // Production trainer mode through the same constructor seam production config uses (#1049): NPC tree rows
        // are bought with SP, not granted at level, so the trainer purchase is the real entry that moves the fold.
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, trainerSpLearn: true);
        var subject = await bench.EnterAsync("subject", "Subject", classId: classId, level: level, clearRecorder: false);
        var watcher = await bench.EnterAsync("eyes", "Eyes", x: 46145, clearRecorder: false);
        SeedPeerSpeeds(bench, subject);
        bench.Rec.Calls.Clear();
        return (bench, clock, subject, watcher);
    }

    /// <summary>
    /// Watchers hold the current spawn-row speeds, exactly as the net layer seeds them on spawn. Seeds AFTER any
    /// state the test sets up directly, so the flush that follows reports the act under test, not the seeding.
    /// </summary>
    static void SeedPeerSpeeds(WorldBench bench, BenchPlayer subject)
    {
        bench.World.PeerVisiblePAtkSpd(subject.Player);
        bench.World.PeerVisibleMAtkSpd(subject.Player);
    }

    static List<StatusUpdateMsg> SpeedUpdatesTo(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Where(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId))
            .Select(a => (StatusUpdateMsg)a[1]!)
            .Where(m => m.ObjectId == subject.ObjectId)
            .Where(m => m.AttributeIds.Contains(0x12) || m.AttributeIds.Contains(0x18))
            .ToList();

    static int CharInfosTo(WorldBench bench, BenchPlayer watcher, BenchPlayer subject) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutCharInfo))
            .Count(a => ((IReadOnlyList<int>)a[0]!).Contains(watcher.ObjectId) && (int)a[1]! == subject.ObjectId);

    static bool HasAttr(StatusUpdateMsg m, int attr, int value) =>
        m.AttributeIds.Zip(m.Values).Any(p => p.First == attr && p.Second == value);

    /// <summary>Run full world steps so the end-of-step stat-broadcast stage drains its dirty set.</summary>
    static void DrainSteps(WorldBench bench, MutableClock clock)
    {
        for (int i = 0; i < 16; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(50);
            bench.World.StepSimulation();
        }

        bench.World.WaitForFanoutIdle();
    }

    /// <summary>
    /// Mobius <c>ItemSkillsListener</c> → <c>addStatFuncs</c> on a trainer purchase: a passive that folds MAtkSpd is
    /// announced as <c>StatusUpdate CAST_SPD</c> (0x18) and the pawn is not rebuilt.
    /// </summary>
    [Fact]
    public async Task Trainer_passive_that_changes_cast_speed_reaches_watcher_as_CAST_SPD_without_char_info()
    {
        var (bench, clock, subject, watcher) = await OpenAsync(Wizard, FastSpellCastingLearnLevel);
        Assert.False(subject.Player.KnownSkills.ContainsKey(FastSpellCasting),
            $"skill {FastSpellCasting} must not be known before the purchase for this test to mean anything");
        int before = bench.World.PlayerStats(subject.Player).MAtkSpd;

        subject.Player.Sp = FastSpellCastingSp;
        Assert.Null(await bench.World.TryAcquireSkillAsync(
            subject.Session, FastSpellCasting, 1, skillType: 0, informing: false, CancellationToken.None));
        Assert.True(subject.Player.KnownSkills.ContainsKey(FastSpellCasting), "the passive row was not learned");

        DrainSteps(bench, clock);

        int after = bench.World.PlayerStats(subject.Player).MAtkSpd;
        Assert.True(after != before, $"skill {FastSpellCasting} must move MAtkSpd for this test to mean anything");
        Assert.Contains(SpeedUpdatesTo(bench, watcher, subject), m => HasAttr(m, 0x18, after)); // CAST_SPD = 0x18
        Assert.Equal(0, CharInfosTo(bench, watcher, subject)); // a speed change must not rebuild the pawn
    }

    /// <summary>
    /// The physical twin: a trainer passive that folds PAtkSpd is announced as <c>StatusUpdate ATK_SPD</c> (0x12).
    /// </summary>
    [Fact]
    public async Task Trainer_passive_that_changes_attack_speed_reaches_watcher_as_ATK_SPD()
    {
        var (bench, clock, subject, watcher) = await OpenAsync(Rogue, BoostAttackSpeedLearnLevel);
        Assert.False(subject.Player.KnownSkills.ContainsKey(BoostAttackSpeed),
            $"skill {BoostAttackSpeed} must not be known before the purchase for this test to mean anything");
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;

        subject.Player.Sp = BoostAttackSpeedSp;
        Assert.Null(await bench.World.TryAcquireSkillAsync(
            subject.Session, BoostAttackSpeed, level: 1, skillType: 0, informing: false, CancellationToken.None));
        Assert.True(subject.Player.KnownSkills.ContainsKey(BoostAttackSpeed), "the passive row was not learned");

        DrainSteps(bench, clock);

        int after = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(after != before, $"skill {BoostAttackSpeed} must move PAtkSpd for this test to mean anything");
        Assert.Contains(SpeedUpdatesTo(bench, watcher, subject), m => HasAttr(m, 0x12, after)); // ATK_SPD = 0x12
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));
    }

    /// <summary>
    /// Mobius <c>EffectRecovery</c> clears the Death Penalty level with no abnormal and no gear publish in the same
    /// act. Level 1 of skill 5076 folds pAtkSpd/mAtkSpd to 0.9, so dropping it restores BOTH speeds and the
    /// knownlist hears the pair (<c>removeStatFuncs</c> → <c>broadcastModifiedStats</c>).
    /// </summary>
    [Fact]
    public async Task Scroll_of_recovery_clearing_the_death_penalty_restores_both_speeds_for_the_watcher()
    {
        var (bench, clock, subject, watcher) = await OpenAsync(Wizard, level: 40);
        Assert.Null(await bench.World.TryGiveItemAsync(subject.Session, ScrollOfRecovery, 1, CancellationToken.None));

        // The level is what the recovery effect removes; the fold reads it directly, so no skill book edit is needed.
        subject.Player.DeathPenaltyLevel = 1;
        SeedPeerSpeeds(bench, subject);
        bench.Rec.Calls.Clear();
        int slowedPAtkSpd = bench.World.PlayerStats(subject.Player).PAtkSpd;
        int slowedMAtkSpd = bench.World.PlayerStats(subject.Player).MAtkSpd;

        int slot = subject.Slot(ScrollOfRecovery);
        Assert.Null(await subject.Use(slot));
        Assert.Equal(0, subject.Player.DeathPenaltyLevel);

        DrainSteps(bench, clock);

        var stats = bench.World.PlayerStats(subject.Player);
        Assert.True(stats.PAtkSpd > slowedPAtkSpd, "clearing skill 5076 must raise PAtkSpd for this test to mean anything");
        Assert.True(stats.MAtkSpd > slowedMAtkSpd, "clearing skill 5076 must raise MAtkSpd for this test to mean anything");
        var updates = SpeedUpdatesTo(bench, watcher, subject);
        Assert.Contains(updates, m => HasAttr(m, 0x12, stats.PAtkSpd));
        Assert.Contains(updates, m => HasAttr(m, 0x18, stats.MAtkSpd));
    }
}
