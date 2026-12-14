using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>Creature.onHitTimer</c> on a miss only sends EVT_EVADED to the target AI (no-op in CreatureAI /
/// AttackableAI, <c>Creature.java:4842-4848</c>). EVT_ATTACKED, <c>reduceCurrentHp</c> and with them the hate all sit
/// inside <c>if (!miss &amp;&amp; damage &gt; 0)</c> (<c>Creature.java:4886, 4955-4959</c>). So a missed first swing must
/// not make a passive monster hate (and attack) the player. A bow hit lands at the full <c>timeAtk</c>
/// (<c>doAttackHitByBow</c> HitTask delay <c>sAtk = timeAtk</c>, <c>Creature.java:1240</c>), the arrow is spent at the swing.
/// </summary>
public sealed class MissAggroAndBowHitTimingTests
{
    const int MobObjectId = 9_600_001;
    const int GremlinNpcId = 20_001;
    const int ShortBow = 13;
    const int WoodenArrow = 17;
    const int PlayerPAtkSpd = 300;

    sealed class Always(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["miss-aggro"] = new("miss-aggro", true,
            [
                new SpawnNpcDefinition(MobObjectId, GremlinNpcId, "Gremlin",
                    NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob, NetBridgeRecorder Rec)> OpenAsync(Random rolls, bool bow)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "miss-aggro", combatRandom: rolls);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.True(kit.World.TryGetEntityById(MobObjectId, out var mob));
        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        mob.MaxHp = 50_000;
        mob.CurHp = 50_000;
        if (bow)
        {
            var bag = player.Inventory!;
            bag.Equip(bag.Add(ShortBow));
            bag.Add(WoodenArrow, 5);
        }
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.PAtkSpd, '=', [PlayerPAtkSpd])];
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobObjectId, CancellationToken.None));
        rec.Calls.Clear();
        return (kit, session, player, mob, rec);
    }

    [Fact]
    public async Task Missed_swing_puts_no_hate_on_a_passive_monster()
    {
        var (kit, session, player, mob, rec) = await OpenAsync(new Always(999), bow: false);
        long swingAt = kit.Now.ToUnixTimeMilliseconds();

        Assert.Null(await kit.World.TryAttackAsync(session, MobObjectId, CancellationToken.None));
        player.Intent.AutoAttackTargetId = 0;
        int hitMs = (int)(ZoneCombat.AttackTimeMs(kit.World.PlayerStats(player).PAtkSpdPrecise) / 2);
        kit.World.RunCombatTimersUntilForTest(swingAt + hitMs + 1);

        // The swing resolved as a miss the client can see: "You have missed." to the attacker, no damage
        // line, no StatusUpdate for the mob (Mobius sends none on a miss), HP untouched.
        var lines = SystemLinesTo(rec, player.ObjectId);
        Assert.Contains(lines, l => l.Key == "combat.missed");
        Assert.DoesNotContain(lines, l => l.Key == "combat.hit_target");
        Assert.Empty(StatusUpdatesFor(rec, mob.ObjectId));
        Assert.Empty(mob.HateList);
        Assert.Equal(0, mob.AggroTargetId);
        Assert.Equal(50_000, mob.CurHp);
    }

    [Fact]
    public async Task Landed_swing_still_puts_hate_on_the_monster()
    {
        var (kit, session, player, mob, _) = await OpenAsync(new Always(0), bow: false);
        long swingAt = kit.Now.ToUnixTimeMilliseconds();

        Assert.Null(await kit.World.TryAttackAsync(session, MobObjectId, CancellationToken.None));
        player.Intent.AutoAttackTargetId = 0;
        int hitMs = (int)(ZoneCombat.AttackTimeMs(kit.World.PlayerStats(player).PAtkSpdPrecise) / 2);
        kit.World.RunCombatTimersUntilForTest(swingAt + hitMs + 1);

        Assert.True(mob.CurHp < 50_000, "the forced roll must land");
        Assert.Contains(player.ObjectId, mob.HateList.Keys);
        Assert.Equal(player.ObjectId, mob.AggroTargetId);
    }

    [Fact]
    public async Task Missed_bow_shot_puts_no_hate_but_still_spends_the_arrow()
    {
        var (kit, session, player, mob, rec) = await OpenAsync(new Always(999), bow: true);
        long swingAt = kit.Now.ToUnixTimeMilliseconds();

        Assert.Null(await kit.World.TryAttackAsync(session, MobObjectId, CancellationToken.None));
        player.Intent.AutoAttackTargetId = 0;
        // Arrow burned at the swing (reduceArrowCount in doAttackHitByBow), before the hit lands.
        Assert.Equal(4, player.Inventory!.GetEquipped(PaperdollSlot.LHand)!.Count);
        int timeAtk = ZoneCombat.AttackTimeMs(kit.World.PlayerStats(player).PAtkSpdPrecise);
        kit.World.RunCombatTimersUntilForTest(swingAt + timeAtk + 1);

        Assert.Contains(SystemLinesTo(rec, player.ObjectId), l => l.Key == "combat.missed");
        Assert.Empty(StatusUpdatesFor(rec, mob.ObjectId));
        Assert.Empty(mob.HateList);
        Assert.Equal(0, mob.AggroTargetId);
        Assert.Equal(4, player.Inventory.GetEquipped(PaperdollSlot.LHand)!.Count);
    }

    [Fact]
    public async Task Bow_hit_lands_at_the_full_timeAtk_not_half_the_swing_interval()
    {
        var (kit, session, player, mob, rec) = await OpenAsync(new Always(0), bow: true);
        long swingAt = kit.Now.ToUnixTimeMilliseconds();
        var stats = kit.World.PlayerStats(player);
        Assert.Equal(WeaponType.Bow, stats.Weapon);
        int timeAtk = ZoneCombat.AttackTimeMs(stats.PAtkSpdPrecise);
        int interval = ZoneCombat.AttackIntervalMs(stats.PAtkSpdPrecise, WeaponType.Bow);
        Assert.True(interval > timeAtk, "a bow adds its reuse on top of timeAtk");

        Assert.Null(await kit.World.TryAttackAsync(session, MobObjectId, CancellationToken.None));
        player.Intent.AutoAttackTargetId = 0;

        kit.World.RunCombatTimersUntilForTest(swingAt + timeAtk - 1);
        Assert.Empty(StatusUpdatesFor(rec, mob.ObjectId));
        Assert.Equal(50_000, mob.CurHp);
        kit.World.RunCombatTimersUntilForTest(swingAt + timeAtk);
        var status = Assert.Single(StatusUpdatesFor(rec, mob.ObjectId));
        Assert.Contains(InterludeStatus.CurHp, status.AttributeIds);
        Assert.True(mob.CurHp < 50_000);
        // The next swing is still gated by timeAtk + reuse.
        Assert.Equal(swingAt + interval, player.Attack.SwingEndUnixMs);
    }

    /// <summary>System lines the bridge sent to one recipient, in order.</summary>
    static List<SystemMessageMsg> SystemLinesTo(NetBridgeRecorder rec, int recipientObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(args => args[0] is IReadOnlyList<int> ids && ids.Contains(recipientObjectId))
            .Select(args => Assert.IsType<SystemMessageMsg>(args[1]))
            .ToList();

    /// <summary>StatusUpdates for one subject (HP changes the client was told about), in order.</summary>
    static List<StatusUpdateMsg> StatusUpdatesFor(NetBridgeRecorder rec, int subjectObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Select(args => Assert.IsType<StatusUpdateMsg>(args[1]))
            .Where(status => status.ObjectId == subjectObjectId)
            .ToList();

    [Theory]
    [InlineData(WeaponType.Bow, 1000, 1000)]
    [InlineData(WeaponType.Dual, 1000, 250)]
    [InlineData(WeaponType.Fist, 1000, 250)]
    [InlineData(WeaponType.Sword, 1000, 500)]
    [InlineData(WeaponType.Pole, 1000, 500)]
    public void First_hit_delay_per_weapon_follows_mobius_doAttack(WeaponType weapon, long timeAtk, long expected) =>
        Assert.Equal(expected, ZoneCombat.FirstHitDelayMs(weapon, timeAtk));
}
