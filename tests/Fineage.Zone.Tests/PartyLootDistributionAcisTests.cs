using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis 382 C6 party loot range (<c>Party.java</c> PARTY_RANGE + 3D <c>MathUtil.checkIfInRange</c>),
/// level cutoff (<c>Party.distributeXpAndSp</c>), dead exclusion (<c>L2Attackable.java</c>), and leader disconnect.
/// </summary>
public sealed class PartyLootDistributionAcisTests
{
    const int Stem = 1864;
    const int Adena = 57;

    /// <summary>
    /// Vertical separation past 3D PARTY_RANGE + player/default-item collision radii (aCis MathUtil.checkIfInRange, includeZ).
    /// </summary>
    public const int PartyReachVerticalMargin = 2000;

    [Fact]
    public async Task After_leader_disconnect_party_by_turn_loot_still_reaches_next_member()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (leaderS, leader) = await kit.EnterAsync(classId: 54, race: 4);
        var (mateS, mate) = await kit.EnterAsync(classId: 54, race: 4, x: leader.X + 20, y: leader.Y, z: leader.Z);
        var (thirdS, third) = await kit.EnterAsync(classId: 54, race: 4, x: leader.X + 40, y: leader.Y, z: leader.Z);

        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, (int)PartyDistributionType.ByTurn, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, default));
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, third.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(thirdS, leader.ObjectId, 1, default));

        await kit.World.LeaveAsync(leaderS, default);

        Assert.Equal("party_leader", await kit.World.TryPartyChangeLeaderAsync(thirdS, mate.ObjectId, default));
        Assert.Null(await kit.World.TryPartyChangeLeaderAsync(mateS, third.ObjectId, default));

        Assert.Null(await kit.World.TryGiveItemAsync(mateS, Stem, 1, default));
        var stem = mate.Inventory!.FindByItemId(Stem)!;
        Assert.Null(await kit.World.TryDropItemAsync(mateS, stem.ObjectId, 1, mate.X + 5, mate.Y, mate.Z, default));

        int groundId = kit.World.FindGroundObjectId();
        long beforeMate = mate.Inventory.CountOf(Stem);
        long beforeThird = third.Inventory!.CountOf(Stem);
        Assert.Null(await kit.World.TryPickupAsync(mateS, groundId, default));
        Assert.Equal(0, kit.World.GroundItemCount());
        Assert.Equal(beforeMate + beforeThird + 1, mate.Inventory.CountOf(Stem) + third.Inventory.CountOf(Stem));
    }

    [Fact]
    public async Task Adena_pickup_excludes_mate_beyond_3D_party_range_on_Z()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s1, leader) = await kit.EnterAsync(classId: 54, race: 4);
        var (_, highMate) = await kit.EnterAsync(
            classId: 54, race: 4, x: leader.X + 10, y: leader.Y, z: leader.Z + PartyReachVerticalMargin);
        kit.World.FormQuestParty(PartyDistributionType.FindersKeepers, leader, highMate);

        Assert.Null(await kit.World.TryGiveItemAsync(s1, Adena, 100, default));
        var bag = leader.Inventory!.FindByItemId(Adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(s1, bag.ObjectId, 100, leader.X + 5, leader.Y, leader.Z, default));

        int groundId = kit.World.FindGroundObjectId();
        long beforeL = leader.Inventory.CountOf(Adena);
        long beforeH = highMate.Inventory!.CountOf(Adena);
        Assert.Null(await kit.World.TryPickupAsync(s1, groundId, default));
        Assert.Equal(beforeL + 100, leader.Inventory.CountOf(Adena));
        Assert.Equal(beforeH, highMate.Inventory.CountOf(Adena));
    }

    [Fact]
    public async Task Adena_pickup_excludes_dead_in_range_party_mate()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s1, leader) = await kit.EnterAsync(classId: 54, race: 4);
        var (_, mate) = await kit.EnterAsync(classId: 54, race: 4, x: leader.X + 15, y: leader.Y, z: leader.Z);
        kit.World.FormQuestParty(PartyDistributionType.FindersKeepers, leader, mate);
        mate.Dead = true;
        mate.CurHp = 0;

        Assert.Null(await kit.World.TryGiveItemAsync(s1, Adena, 80, default));
        var bag = leader.Inventory!.FindByItemId(Adena)!;
        Assert.Null(await kit.World.TryDropItemAsync(s1, bag.ObjectId, 80, leader.X + 5, leader.Y, leader.Z, default));

        int groundId = kit.World.FindGroundObjectId();
        long beforeL = leader.Inventory.CountOf(Adena);
        Assert.Null(await kit.World.TryPickupAsync(s1, groundId, default));
        Assert.Equal(beforeL + 80, leader.Inventory.CountOf(Adena));
    }

    [Fact]
    public void Three_d_party_reach_matches_acis_collision_inflated_sphere()
    {
        int reach = PartyLootRules.PartyRange + ZoneCombat.PlayerCollisionRadius * 2;
        Assert.True(ZoneCombat.InPartyKillRange(
            0, 0, 0, ZoneCombat.PlayerCollisionRadius,
            0, 0, reach - 1, ZoneCombat.PlayerCollisionRadius));
        Assert.False(ZoneCombat.InPartyKillRange(
            0, 0, 0, ZoneCombat.PlayerCollisionRadius,
            0, 0, reach + 1, ZoneCombat.PlayerCollisionRadius));
    }
}