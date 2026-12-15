using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1230 follow-up: every source that can move a peer-visible speed must reach the knownlist as a
/// <c>StatusUpdate</c> ATK_SPD (0x12) / CAST_SPD (0x18), the way Mobius
/// <c>Creature.broadcastModifiedStats</c> (Creature.java:3660-3712) does from every
/// <c>addStatFuncs</c> (<c>:3482-3490</c>) / <c>removeStatFuncs</c> (<c>:3573-3582</c>) /
/// <c>removeStatsOwner</c> (<c>:3609-3656</c>) call — not only from an abnormal or a gear publish.
/// <para>
/// The two sources below change the passive fold with no abnormal and no <c>CharInfo</c> in the same act:
/// a tree passive bought from a trainer (<c>TryAcquireSkillAsync</c> → <c>RefreshKnownSkills</c>) and a
/// death-penalty level raised by a real monster death (skill 5076, folded by <c>FoldDeathPenalty</c>).
/// Both move PAtkSpd/MAtkSpd through <c>PlayerStatMods</c>; Mobius announces them because the func list
/// itself changed.
/// </para>
/// <para>
/// Real entries only — the trainer purchase and the monster death. No <c>*ForTest</c> stat hook, no
/// reflection: the tests read the live stat line and the recorded fan-out.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetStatBroadcastSourceTests
{
    /// <summary>Human Wizard (class 11): Fast Spell Casting 228 lvl 1 is an NPC row at level 25, 5500 SP.</summary>
    const int Wizard = 11;
    const int FastSpellCasting = 228;
    const int FastSpellCastingLevel = 1;
    const int FastSpellCastingLearnLevel = 25;
    const int FastSpellCastingSp = 5_500;

    /// <summary>Human Rogue (class 7): Boost Attack Speed 168 lvl 1 is an NPC row at level 36, 31000 SP.</summary>
    const int Rogue = 7;
    const int BoostAttackSpeed = 168;
    const int BoostAttackSpeedLearnLevel = 36;
    const int BoostAttackSpeedSp = 31_000;

    /// <summary>Level 10 is the first level that is no longer Lucky, so the death penalty roll can fire.</summary>
    const int DeathPenaltyLevel = 10;

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Subject, BenchPlayer Watcher)> OpenAsync(
        int classId, int level, DeathRuleCatalog? deathRules = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            deathRules: deathRules);
        // Mobius SP-learn mode (production default): NPC tree rows are bought, not granted at level, so the
        // trainer purchase is the real entry that changes the passive fold here.
        bench.World.TrainerSpLearn = true;
        var subject = await bench.EnterAsync("subject", "Subject", classId: classId, level: level, clearRecorder: false);
        var watcher = await bench.EnterAsync("eyes", "Eyes", x: 46145, y: 41251, clearRecorder: false);
        // Watchers hold the current spawn-row speeds, exactly as the net layer seeds them on spawn.
        bench.World.PeerVisiblePAtkSpd(subject.Player);
        bench.World.PeerVisibleMAtkSpd(subject.Player);
        bench.Rec.Calls.Clear();
        return (bench, clock, subject, watcher);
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

    [Fact]
    public async Task Trainer_passive_that_changes_cast_speed_reaches_watcher_as_CAST_SPD_without_char_info()
    {
        var (bench, clock, subject, watcher) = await OpenAsync(Wizard, FastSpellCastingLearnLevel);
        Assert.False(subject.Player.KnownSkills.ContainsKey(FastSpellCasting),
            $"skill {FastSpellCasting} must not be known before the purchase for this test to mean anything");
        int before = bench.World.PlayerStats(subject.Player).MAtkSpd;

        subject.Player.Sp = FastSpellCastingSp;
        string? refusal = await bench.World.TryAcquireSkillAsync(
            subject.Session, FastSpellCasting, FastSpellCastingLevel, skillType: 0, informing: false, CancellationToken.None);
        Assert.Null(refusal);
        Assert.True(subject.Player.KnownSkills.ContainsKey(FastSpellCasting), "the passive row was not learned");

        DrainSteps(bench, clock);

        int after = bench.World.PlayerStats(subject.Player).MAtkSpd;
        Assert.True(after != before, $"skill {FastSpellCasting} must move MAtkSpd for this test to mean anything");
        Assert.Contains(SpeedUpdatesTo(bench, watcher, subject), m => HasAttr(m, 0x18, after)); // CAST_SPD = 0x18
        Assert.Equal(0, CharInfosTo(bench, watcher, subject)); // a speed change must not rebuild the pawn
    }

    [Fact]
    public async Task Trainer_passive_that_changes_attack_speed_reaches_watcher_as_ATK_SPD()
    {
        var (bench, clock, subject, watcher) = await OpenAsync(Rogue, BoostAttackSpeedLearnLevel);
        Assert.False(subject.Player.KnownSkills.ContainsKey(BoostAttackSpeed),
            $"skill {BoostAttackSpeed} must not be known before the purchase for this test to mean anything");
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;

        subject.Player.Sp = BoostAttackSpeedSp;
        string? refusal = await bench.World.TryAcquireSkillAsync(
            subject.Session, BoostAttackSpeed, level: 1, skillType: 0, informing: false, CancellationToken.None);
        Assert.Null(refusal);
        Assert.True(subject.Player.KnownSkills.ContainsKey(BoostAttackSpeed), "the passive row was not learned");

        DrainSteps(bench, clock);

        int after = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(after != before, $"skill {BoostAttackSpeed} must move PAtkSpd for this test to mean anything");
        Assert.Contains(SpeedUpdatesTo(bench, watcher, subject), m => HasAttr(m, 0x12, after)); // ATK_SPD = 0x12
        Assert.Equal(0, CharInfosTo(bench, watcher, subject));
    }

    [Fact]
    public async Task Death_penalty_raised_by_a_monster_death_reaches_watcher_as_ATK_SPD()
    {
        // Mobius calculateDeathPenaltyBuffLevel -> increaseDeathPenaltyBuffLevel -> addSkill(5076) -> addStatFuncs
        // -> broadcastModifiedStats. Skill 5076 folds pAtkSpd/mAtkSpd, so the knownlist must hear about it.
        var (bench, clock, subject, watcher) = await OpenAsync(
            Wizard,
            DeathPenaltyLevel,
            DeathRuleCatalog.ForTest(chance: 100, respawnHp: 0.65, respawnMp: 0.0));
        int before = bench.World.PlayerStats(subject.Player).PAtkSpd;

        Assert.True(bench.World.TryGetEntityById(bench.World.NpcObjectIds.First(), out var npc));
        bench.World.KillPlayerByNpcForTest(subject.Player, npc);
        Assert.Equal(1, subject.Player.DeathPenaltyLevel);

        DrainSteps(bench, clock);

        int after = bench.World.PlayerStats(subject.Player).PAtkSpd;
        Assert.True(after != before, "death penalty 5076 must move PAtkSpd for this test to mean anything");
        Assert.Contains(SpeedUpdatesTo(bench, watcher, subject), m => HasAttr(m, 0x12, after));
    }
}
