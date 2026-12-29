using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 parity: one shared 15 s owner combat stance for owner and summon (#1508).</summary>
[Trait("Category", "Integration")]
public sealed class SummonOwnerCombatStanceTests
{
    const int SummonKat = 1111;
    const int PowerStrike = 3;
    const int SquiresSword = 2369;
    const int Gremlin = 20001;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty),
            clock);
    }

    static async Task<BenchPlayer> SummonerAsync(WorldBench bench, string name)
    {
        var p = await bench.EnterAsync(name.ToLowerInvariant(), name, [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
        p.Player.KnownSkills[SummonKat] = 1;
        p.Player.CurMp = p.Player.MaxMp = 2000;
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

    static void SelectTarget(BenchPlayer owner, int targetId) => owner.Session.SelectedTargetId = targetId;

    static List<(int ObjectId, bool InStance)> AttackStanceFanouts(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackStance))
            .Select(a => ((int)a[1]!, (bool)a[3]!))
            .ToList();

    static bool HasStance(WorldBench bench, int objectId, bool inStance) =>
        AttackStanceFanouts(bench).Any(s => s.ObjectId == objectId && s.InStance == inStance);

    static async Task OrderSummonAttackAsync(WorldBench bench, BenchPlayer owner, int mobId)
    {
        SelectTarget(owner, mobId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 22, false, false, Ct));
    }

    [Fact]
    public async Task Owner_and_summon_exit_combat_stance_after_15_seconds_idle()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Idle");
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
        var owner = await SummonerAsync(bench, "Summ");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        await OrderSummonAttackAsync(bench, owner, mob.ObjectId);
        await RunCombatAsync(bench, clock, 20);
        long now = clock.Now.ToUnixTimeMilliseconds();
        Assert.True(owner.Player.CombatUntilUnixMs > now);
        Assert.Equal(0, kat.CombatUntilUnixMs);

        Assert.Equal(RestartProtocol.Combat, await bench.World.RestartRefusalAsync(owner.Session, Ct));
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        Assert.Equal(ZoneWorld.SysMsgServitorInBattle,
            bench.Rec.Of("FanoutSystemMessage").Select(a => (SystemMessageMsg)a[1]!).Last().Id);
    }

    [Fact]
    public async Task Only_owner_fighting_keeps_summon_in_shared_combat_stance()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Owner");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        Assert.Equal(kat.ObjectId, owner.Player.SummonObjectId);
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        Assert.Equal(0, kat.CombatUntilUnixMs);
        Assert.True(kat.StanceShown);
        Assert.True(owner.Player.StanceShown);

        owner.Player.KnownSkills[PowerStrike] = 1;
        owner.Player.Inventory!.Equip(owner.Player.Inventory.Add(SquiresSword));
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        Assert.Null(await bench.World.TryMoveAsync(owner.Session, mob.X, mob.Y, mob.Z, Ct));
        Assert.Null(await bench.World.TrySelectTargetAsync(owner.Session, mob.ObjectId, Ct));
        owner.Player.CurMp = owner.Player.MaxMp;
        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, PowerStrike, mob.ObjectId, Ct));
        Assert.True(owner.Player.CombatUntilUnixMs > now);
    }

    [Fact]
    public async Task Summon_death_stops_summon_stance_but_owner_timer_can_remain()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "PetDie");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        kat.StanceShown = true;
        bench.Rec.Calls.Clear();
        bench.World.SummonDiedOnStep(kat, mob, clock.Now.ToUnixTimeMilliseconds());
        Assert.True(owner.Player.CombatUntilUnixMs > clock.Now.ToUnixTimeMilliseconds());
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && !s.InStance);
    }

    [Fact]
    public async Task Owner_death_sends_combat_stance_stop_to_summon()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Die");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 120, Y, Z);
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, clock.Now.ToUnixTimeMilliseconds());
        kat.StanceShown = true;
        bench.Rec.Calls.Clear();
        bench.World.KillPlayerByNpcOnStep(owner.Player, mob);
        Assert.Contains(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && !s.InStance);
    }

    [Fact]
    public async Task Unsummon_blocked_until_shared_timer_expires()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Unsum");
        _ = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.CombatUntilUnixMs = clock.Now.ToUnixTimeMilliseconds() + 10_000;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        Assert.NotNull(bench.World.SummonOfOnStep(owner.Player));

        owner.Player.CombatUntilUnixMs = 0;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 52, false, false, Ct));
        Assert.Null(bench.World.SummonOfOnStep(owner.Player));
    }

    [Fact]
    public async Task Spawn_in_view_includes_attack_stance_for_owner_and_summon_when_timer_active()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Spawn");
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var ownerId = new EntityId(1, 1);
        var summonId = new EntityId(2, 1);

        var ownerFollowUps = NetEnterWorldProjector.BuildPresenceFollowUps(owner.Player, ownerId, bench.World);
        Assert.Contains(ownerFollowUps, f => f.Opcode == NetOpcode.AutoAttackStart);

        var summonFollowUps = NetEnterWorldProjector.BuildPresenceFollowUps(kat, summonId, bench.World);
        Assert.Contains(summonFollowUps, f => f.Opcode == NetOpcode.AutoAttackStart);

        owner.Player.CombatUntilUnixMs = 0;
        var after = NetEnterWorldProjector.BuildPresenceFollowUps(kat, summonId, bench.World);
        Assert.DoesNotContain(after, f => f.Opcode == NetOpcode.AutoAttackStart);
    }
}