using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Fast unit coverage for #1508 shared owner combat stance (runs in unit-zone CI).</summary>
public sealed class SummonOwnerCombatStanceFastTests
{
    const int SummonKat = 1111;
    const int StriderBugle = 4422;
    const int Gremlin = 20001;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty),
            clock);
    }

    static async Task<BenchPlayer> SummonerAsync(WorldBench bench, string name, params StoredItem[] extra)
    {
        var items = new List<StoredItem> { new(57, 1000, -1) };
        items.AddRange(extra);
        var p = await bench.EnterAsync(name.ToLowerInvariant(), name, [.. items], level: 40, x: X, y: Y, z: Z);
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

    static List<(int ObjectId, bool InStance)> AttackStanceFanouts(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackStance))
            .Select(a => ((int)a[1]!, (bool)a[3]!))
            .ToList();

    static int CollarObjectId(BenchPlayer owner, int itemId) =>
        owner.Inventory.Items.Single(i => i.ItemId == itemId).ObjectId;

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

        kat.Dead = true;
        kat.CurHp = 0;
        var deadSummon = NetEnterWorldProjector.BuildPresenceFollowUps(kat, summonId, bench.World);
        Assert.DoesNotContain(deadSummon, f => f.Opcode == NetOpcode.AutoAttackStart);

        owner.Player.CombatUntilUnixMs = 0;
        kat.Dead = false;
        kat.CurHp = kat.MaxHp;
        var after = NetEnterWorldProjector.BuildPresenceFollowUps(kat, summonId, bench.World);
        Assert.DoesNotContain(after, f => f.Opcode == NetOpcode.AutoAttackStart);
    }

    [Fact]
    public async Task Dead_summon_after_owner_combat_ticks_send_no_auto_attack_start()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "DeadTick");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        kat.StanceShown = true;
        bench.Rec.Calls.Clear();
        bench.World.SummonDiedOnStep(kat, null, now);
        await RunCombatAsync(bench, clock, 25);
        Assert.DoesNotContain(AttackStanceFanouts(bench), s => s.ObjectId == kat.ObjectId && s.InStance);
        Assert.Empty(AttackStanceFanouts(bench).Where(s => s.ObjectId == kat.ObjectId && s.InStance).ToList());
    }

    [Fact]
    public async Task Shared_combat_mount_refusal_uses_strider_in_battle_message_first()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Mount", new StoredItem(StriderBugle, 1, -1, 55));
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, CollarObjectId(owner, StriderBugle), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var strider = bench.World.SummonOfOnStep(owner.Player)!;
        strider.Summon!.Pet!.Fed = 10_000;
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        bench.Rec.Calls.Clear();

        Assert.Equal(MountProtocol.Blocked,
            await bench.World.TryCharacterActionAsync(owner.Session, ActionProtocol.RideMount, 0, Ct));
        var line = (SystemMessageMsg)bench.Rec.Of("FanoutSystemMessage").Last()[1]!;
        Assert.Equal(MountProtocol.SysMsgStriderInBattle, line.Id);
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
    public async Task Only_owner_fighting_keeps_summon_in_shared_combat_stance()
    {
        var (bench, clock) = Open();
        var owner = await SummonerAsync(bench, "Owner");
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        long now = clock.Now.ToUnixTimeMilliseconds();
        bench.World.RefreshSharedOwnerCombatStance(owner.Player, now);
        Assert.Equal(0, kat.CombatUntilUnixMs);
        Assert.True(kat.StanceShown);
        Assert.True(owner.Player.StanceShown);
        Assert.True(owner.Player.CombatUntilUnixMs > now);
    }
}