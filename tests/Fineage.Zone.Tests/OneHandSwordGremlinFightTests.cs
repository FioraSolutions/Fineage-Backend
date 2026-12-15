using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// End to end, one-handed sword vs Gremlin (npc 20001), the setup of the 2026-11-28 playtest (LOLKA, Sword, pAtkSpd
/// 416): click the mob, run up, swing at the Mobius cadence (<c>calculateTimeBetweenAttacks</c> = 500000 / pAtkSpd on
/// the 200 ms tick), each hit at atkMs / 2, one Die on the killing hit, nothing after it; and move + attack spam
/// cannot start swings faster than atkMs (Mobius <c>attackEndTime</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class OneHandSwordGremlinFightTests
{
    const int GremlinNpcId = 20_001;
    const int GremlinObjectId = 9_500_101;
    const int ShortSword = 1;
    const int StepMs = ZoneCombat.AutoAttackTickMs;

    static SpawnCatalog Map(int dx) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["sword-gremlin"] = new("sword-gremlin", true,
            [
                new SpawnNpcDefinition(GremlinObjectId, GremlinNpcId, "Gremlin",
                    NetTestKit.ElfX + dx, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253,
                    Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static int CeilToTick(long ms) => (int)(ms % StepMs == 0 ? ms : (ms / StepMs + 1) * StepMs);

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob, NetBridgeRecorder Rec)>
        RigAsync(int dx, int seed)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(dx), "sword-gremlin", combatRandom: new Random(seed));
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var bag = player.Inventory!;
        bag.Equip(bag.Add(ShortSword));
        Assert.Equal(Fineage.Game.WeaponType.Sword, kit.World.PlayerStats(player).Weapon);
        Assert.True(kit.World.TryGetEntityById(GremlinObjectId, out var mob));
        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, session, player, mob, rec);
    }

    static List<AttackMsg> SwingsBy(NetBridgeRecorder rec, int attacker) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(a => Assert.IsType<AttackMsg>(a[1]))
            .Where(a => a.AttackerObjectId == attacker)
            .ToList();

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public async Task Sword_runs_up_swings_at_mobius_cadence_and_the_gremlin_dies_once_on_the_killing_hit(int seed)
    {
        var (kit, session, player, mob, rec) = await RigAsync(dx: 250, seed);
        mob.MaxHp = 200;
        mob.CurHp = 200;
        var ps = kit.World.PlayerStats(player);
        int atkMs = ZoneCombat.AttackTimeMs(ps.PAtkSpdPrecise);
        int swingStep = CeilToTick(atkMs);
        int hitStep = CeilToTick(atkMs / 2);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, GremlinObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, GremlinObjectId, CancellationToken.None));
        Assert.Empty(SwingsBy(rec, player.ObjectId)); // out of reach: the click starts the approach, no swing
        Assert.Equal(GremlinObjectId, player.Intent.ApproachTargetId);

        var swingTicks = new List<long>();
        var hpDrops = new List<(long Tick, int Hp)>();
        int hp = mob.CurHp;
        long? deathTick = null;
        for (int step = 0; step < 300 && deathTick == null; step++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + StepMs);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
            long now = kit.Now.ToUnixTimeMilliseconds();
            int seen = SwingsBy(rec, player.ObjectId).Count;
            if (seen > swingTicks.Count)
            {
                Assert.Equal(swingTicks.Count + 1, seen);
                Assert.True(ZoneCombat.Within(player.X, player.Y, mob.X, mob.Y, ZoneCombat.SurroundingRegionRange));
                swingTicks.Add(now);
            }
            if (mob.CurHp < hp)
            {
                hpDrops.Add((now, mob.CurHp));
                hp = mob.CurHp;
            }
            if (mob.Dead)
                deathTick = now;
        }

        Assert.True(deathTick != null, $"Gremlin still alive after {swingTicks.Count} swings, hp {mob.CurHp}");
        Assert.True(swingTicks.Count >= 2, $"only {swingTicks.Count} swing(s)");

        // Cadence: every swing atkMs after the previous one, honoured on the tick (atk 1199 -> 1200 at pAtkSpd 416).
        for (int i = 1; i < swingTicks.Count; i++)
            Assert.True(swingTicks[i] - swingTicks[i - 1] == swingStep,
                $"swing {i} came {swingTicks[i] - swingTicks[i - 1]} ms after the previous; atkMs {atkMs} -> {swingStep}");

        // Every HP drop is a hit atkMs/2 after one of the swings.
        foreach (var (tick, _) in hpDrops)
            Assert.Contains(swingTicks, s => tick - s == hitStep);

        // Die on the killing hit's tick, exactly once, and the fight stops there.
        Assert.Equal(hpDrops[^1].Tick, deathTick);
        Assert.Equal(0, mob.CurHp);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDie)), d => (int)d[1]! == GremlinObjectId);
        int swingsAtDeath = SwingsBy(rec, player.ObjectId).Count;
        for (int i = 0; i < 15; i++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + StepMs);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }
        Assert.Equal(swingsAtDeath, SwingsBy(rec, player.ObjectId).Count);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDie)), d => (int)d[1]! == GremlinObjectId);
    }

    [Fact]
    public async Task Sword_move_and_attack_spam_cannot_swing_faster_than_atkMs()
    {
        var (kit, session, player, mob, rec) = await RigAsync(dx: 30, seed: 3);
        mob.MaxHp = 50_000;
        mob.CurHp = 50_000;
        int atkMs = ZoneCombat.AttackTimeMs(kit.World.PlayerStats(player).PAtkSpdPrecise);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, GremlinObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, GremlinObjectId, CancellationToken.None));
        var swingTicks = new List<long> { kit.Now.ToUnixTimeMilliseconds() };
        long end = swingTicks[0] + 6L * atkMs;
        while (kit.Now.ToUnixTimeMilliseconds() < end)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + StepMs);
            // The playtest pattern: ground click next to the mob, then the mob, every tick.
            Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX + 5, NetTestKit.ElfY + 5, NetTestKit.ElfZ,
                CancellationToken.None));
            Assert.Null(await kit.World.TryAttackAsync(session, GremlinObjectId, CancellationToken.None));
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
            int seen = SwingsBy(rec, player.ObjectId).Count;
            for (int i = swingTicks.Count; i < seen; i++)
                swingTicks.Add(kit.Now.ToUnixTimeMilliseconds());
        }

        Assert.True(swingTicks.Count >= 5, $"spam starved the attack: {swingTicks.Count} swings in {6 * atkMs} ms");
        for (int i = 1; i < swingTicks.Count; i++)
            Assert.True(swingTicks[i] - swingTicks[i - 1] >= atkMs,
                $"swing {i} {swingTicks[i] - swingTicks[i - 1]} ms after the previous; atkMs {atkMs}");
    }
}
