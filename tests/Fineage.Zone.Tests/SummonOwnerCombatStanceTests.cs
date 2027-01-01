using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 parity: shared owner combat stance integration (#1508).</summary>
[Trait("Category", "Integration")]
public sealed class SummonOwnerCombatStanceTests
{
    const int SummonKat = 1111;
    const int SummonSeraphim = 1332;
    const int SummonSoulless = 1278;
    const int PowerStrike = 3;
    const int SquiresSword = 2369;
    const int Gremlin = 20001;
    const int X = NetTestKit.CombatX, Y = NetTestKit.CombatY, Z = NetTestKit.CombatZ;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty),
            clock);
    }

    static async Task<BenchPlayer> SummonerAsync(
        WorldBench bench, string account, string name, int skillId = SummonKat, int x = X, int y = Y, int z = Z)
    {
        var p = await bench.EnterAsync(account, name, [new StoredItem(57, 1000, -1)], level: 40, x: x, y: y, z: z);
        p.Player.KnownSkills[skillId] = 1;
        p.Player.CurMp = p.Player.MaxMp = 5000;
        return p;
    }

    static async Task RunCombatAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    static async Task RunUntilSummonSkillDoneAsync(WorldBench bench, MutableClock clock, ZoneEntity summon, int maxSteps = 200)
    {
        long Now() => clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < maxSteps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            if (summon.Summon!.PendingSkillId == 0 && summon.CastingUntilMs <= Now() && summon.PendingHit == null)
                return;
        }

        Assert.Fail("summon skill did not finish");
    }

    static void SelectTarget(BenchPlayer owner, int targetId) => owner.Session.SelectedTargetId = targetId;

    static List<(int ObjectId, bool InStance)> AttackStanceFanouts(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackStance))
            .Select(a => ((int)a[1]!, (bool)a[3]!))
            .ToList();

    static async Task OrderSummonAttackAsync(WorldBench bench, BenchPlayer owner, int mobId)
    {
        SelectTarget(owner, mobId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 22, false, false, Ct));
    }

    [Fact]
    public async Task Owner_and_summon_exit_combat_stance_after_15_seconds_idle()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "stanceidle", "Idle");
        _ = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        await OrderSummonAttackAsync(bench, owner, mob.ObjectId);
        await RunCombatAsync(bench, clock, 40);

        clock.Now = clock.Now.AddMilliseconds(ClanProtocol.CombatStanceMillis + ZoneSimulationSettings.StepMilliseconds);
        bench.Rec.Calls.Clear();
        await RunCombatAsync(bench, clock, 5);

        long now = clock.Now.ToUnixTimeMilliseconds();
        var kat = bench.World.SummonOfOnStep(owner.Player)!;
        Assert.True(owner.Player.CombatUntilUnixMs <= now);
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == owner.ObjectId && !s.InStance);
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && !s.InStance);
    }

    [Fact]
    public async Task Only_summon_fighting_blocks_restart_unsummon_and_raises_owner_stance()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "stancesumm", "Summ");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        await OrderSummonAttackAsync(bench, owner, mob.ObjectId);
        await RunCombatAsync(bench, clock, 20);
        long now = clock.Now.ToUnixTimeMilliseconds();
        Assert.True(owner.Player.CombatUntilUnixMs > now);
        Assert.Equal(0, kat.CombatUntilUnixMs);

        Assert.Equal(RestartProtocol.Combat, await bench.World.RestartRefusalAsync(owner.Session, Ct));
        Assert.Equal(RestartProtocol.Combat, await bench.World.LogoutRefusalAsync(owner.Session, Ct));
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        Assert.Equal(ZoneWorld.SysMsgServitorInBattle,
            bench.Rec.Of("FanoutSystemMessage").Select(a => (SystemMessageMsg)a[1]!).Last().Id);
    }

    [Fact]
    public async Task Summon_death_stops_summon_stance_but_owner_timer_can_remain()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "stancepetdie", "PetDie");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        kat.StanceShown = true;
        bench.Rec.Calls.Clear();
        bench.World.SummonDiedOnStep(kat, null, now);
        await RunCombatAsync(bench, clock, 30);
        Assert.True(owner.Player.CombatUntilUnixMs > clock.Now.ToUnixTimeMilliseconds());
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && !s.InStance);
        Assert.DoesNotContain(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && s.InStance);
    }

    [Fact]
    public async Task Owner_death_sends_combat_stance_stop_without_restart_on_later_ticks()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "stancedie", "Die");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        await OrderSummonAttackAsync(bench, owner, mob.ObjectId);
        await RunCombatAsync(bench, clock, 10);
        bench.Rec.Calls.Clear();
        bench.World.KillPlayerByNpcOnStep(owner.Player, mob);
        await RunCombatAsync(bench, clock, 25);
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && !s.InStance);
        Assert.DoesNotContain(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && s.InStance);
    }

    [Fact]
    public async Task Summon_heal_and_buff_leave_owner_timer_unchanged_debuff_starts_it()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "stanceheal", "Heal");
        owner.Player.KnownSkills[SummonSeraphim] = 1;
        owner.Player.KnownSkills[SummonSoulless] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        owner.Player.CombatUntilUnixMs = 0;
        SelectTarget(owner, owner.ObjectId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 45, false, false, Ct));
        await RunUntilSummonSkillDoneAsync(bench, clock, kat);
        Assert.Equal(0, owner.Player.CombatUntilUnixMs);

        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        owner.Player.CombatUntilUnixMs = 0;
        var seraph = bench.World.SpawnServitor(owner.Player, SummonSeraphim, 6)!;
        SelectTarget(owner, owner.ObjectId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1008, false, false, Ct));
        await RunUntilSummonSkillDoneAsync(bench, clock, seraph);
        Assert.Equal(0, owner.Player.CombatUntilUnixMs);

        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        owner.Player.CombatUntilUnixMs = 0;
        var shade = bench.World.SpawnServitor(owner.Player, SummonSoulless, 1)!;
        SelectTarget(owner, mob.ObjectId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 36, false, false, Ct));
        await RunUntilSummonSkillDoneAsync(bench, clock, shade);
        Assert.True(owner.Player.CombatUntilUnixMs > clock.Now.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Summon_vs_summon_sets_both_owner_timers_and_zero_local_summon_clocks()
    {
        var (bench, clock) = Open();
        var ownerA = await SummonerAsync(bench, "stancea", "FighterA");
        var ownerB = await SummonerAsync(bench, "stanceb", "FighterB", x: X + 40);
        var katA = bench.World.SpawnServitor(ownerA.Player, SummonKat, 1)!;
        var katB = bench.World.SpawnServitor(ownerB.Player, SummonKat, 1)!;
        SelectTarget(ownerA, katB.ObjectId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(ownerA.Session, 22, ctrl: true, shift: false, Ct));
        await RunCombatAsync(bench, clock, 60);
        long now = clock.Now.ToUnixTimeMilliseconds();
        Assert.True(ownerA.Player.CombatUntilUnixMs > now);
        Assert.True(ownerB.Player.CombatUntilUnixMs > now);
        Assert.Equal(0, katA.CombatUntilUnixMs);
        Assert.Equal(0, katB.CombatUntilUnixMs);
    }
}