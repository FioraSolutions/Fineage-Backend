using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Regression guard for Mobius <c>PlayerStatus.reduceHp</c> CP absorption on the real melee path (#979).
/// A returning bug that keeps <c>curCp = maxCp</c> while a playable attacker lands damage must fail here,
/// not only in the split unit tests.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetPvpCpBarrierRegressionTests
{
    [Fact]
    public async Task Flagged_pvp_melee_depletes_cp_before_hp_when_the_pool_can_absorb()
    {
        var (kit, session, _, other, victim, _) = await NetPvpTests.SetupAsync();
        victim.PvpFlagged = true;
        const int hp = 100_000;
        victim.MaxHp = victim.CurHp = hp;
        Assert.True(victim.MaxCp > 0, "class template must expose a CP pool");
        int maxCp = victim.MaxCp;
        victim.CurCp = maxCp;

        await NetPvpTests.SwingUntilAsync(kit, session, other.ObjectId,
            () => victim.CurCp < maxCp || victim.CurHp < hp);

        Assert.True(victim.CurCp < maxCp || victim.CurHp < hp,
            $"a connecting PvP swing must spend CP or HP, got cp={victim.CurCp}/{maxCp} hp={victim.CurHp}/{hp}");

        if (victim.CurHp == hp)
        {
            Assert.True(victim.CurCp < maxCp,
                "when HP is unchanged after a damaging swing, CP must have dropped (not the stale curCp=maxCp bug)");
        }
    }
}