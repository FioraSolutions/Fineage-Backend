using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// A master Ctrl-attacking their own summon. Mobius <c>AttackRequest</c> to <c>Creature.onForcedAttack</c> has no
/// owner exclusion, so the swing must start, and <c>Creature.doAttack</c> skips <c>updatePvPStatus</c> for
/// <c>player.getSummon()</c>, so the owner must not flag.
/// </summary>
public sealed class OwnSummonAttackTests
{
    const int SummonKat = 1111;
    const int X = -90518, Y = 248260, Z = -3568;

    // The playtest sat inside mage_start_peace_1 (data/peace-zones.json), which is the gate that refused the hit.
    static PeaceZone MageStartPeace() => new()
    {
        Name = "mage_start_peace_1",
        MinZ = -3699,
        MaxZ = -2699,
        Nodes =
        [
            (-90034, 248143), (-89960, 248698), (-90520, 248847), (-91136, 248445),
            (-91270, 248296), (-91328, 248092), (-91250, 247867), (-91063, 247704),
            (-90863, 247676), (-90638, 247748),
        ],
        MinX = -91328,
        MaxX = -89960,
        MinY = 247676,
        MaxY = 248847,
    };

    static async Task<(WorldBench Bench, BenchPlayer Owner, ZoneEntity Kat)> OpenAsync()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var owner = await bench.EnterAsync("tamer", "Tamer", [new StoredItem(57, 1000, -1)], x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        bench.Rec.Calls.Clear();
        return (bench, owner, kat);
    }

    [Fact]
    public async Task Ctrl_attack_on_own_servitor_starts_the_swing_without_flagging()
    {
        var (bench, owner, kat) = await OpenAsync();

        // Mobius AttackRequest: first packet selects when the servitor was not targeted yet.
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, true));
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, true));

        Assert.Contains(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == kat.ObjectId);
        Assert.False(owner.Player.PvpFlagged);
    }

    [Fact]
    public async Task Plain_click_on_own_servitor_only_targets()
    {
        var (bench, owner, kat) = await OpenAsync();

        // Mobius onIntentionAttack → doAttack keeps the request silent (ActionFailed, no error code) for the
        // owner's summon; the point of the test is that no swing starts, not the shape of the null reply.
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, false));

        Assert.DoesNotContain(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == kat.ObjectId);
        Assert.Equal(0, owner.Player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Ctrl_attack_on_own_servitor_inside_a_peace_zone_still_swings()
    {
        var (bench, owner, kat) = await OpenAsync();
        bench.World.Peace = new PeaceZones([MageStartPeace()]);
        Assert.True(bench.World.Peace.Contains(owner.Player.X, owner.Player.Y, owner.Player.Z));
        bench.Rec.Calls.Clear();

        // Mobius isInsidePeaceZone(attacker, target) needs BOTH sides to be Playable, and a summon's acting player
        // is its master, so a master standing in a town peace zone would never be able to hit its own pet. The
        // owner is not a third party to the summon: the peace gate must not answer for this pair.
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, true));
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, true));

        Assert.Contains(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == kat.ObjectId);
    }
}
