using Fineage.Protocol;
using Fineage.Zone.Drops;
using Fineage.Zone.Net;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Fineage.Zone.Rewards;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1595: immutable <see cref="Fineage.Zone.Party.PartyMembershipCatalog"/> for kill XP/loot/quest credit under
/// <see cref="ParallelRegionExecutor"/> with live invite-formed parties (not <c>FormQuestParty</c>).
/// </summary>
public sealed class PartyKillSnapshotTests
{
    const int GremlinNpcId = MobiusDropTestSeed.TrainingHallGremlinNpcId;
    const long GremlinExp = 29;
    const int GremlinSp = 2;

    static SpawnCatalog GremlinMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["party_kill"] = new("party_kill", true,
            [
                new SpawnNpcDefinition(GremlinNpcId, GremlinNpcId, "Gremlin", NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 200,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: 1, Exp: GremlinExp, Sp: GremlinSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneEntity Mob)> SetupParallelAsync(int simulationSeed = 1595)
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            GremlinMap(),
            "party_kill",
            regionExecutor: new ParallelRegionExecutor(4),
            simulationSeed: simulationSeed);
        Assert.True(kit.World.TryGetEntityById(GremlinNpcId, out var mob));
        await Task.CompletedTask;
        return (kit, mob);
    }

    static void SetLevel10(NetTestKit kit, ZoneEntity player)
    {
        player.Level = 10;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
    }

    static long ExpGain(NetTestKit kit, ZoneEntity player, long baseline) => player.Exp - baseline;

    [Fact]
    public async Task Invite_formed_party_at_L10_splits_gremlin_exp_16_16_under_parallel_executor()
    {
        var (kit, mob) = await SetupParallelAsync();
        var (leaderS, leader) = await kit.EnterAsync();
        var (mateS, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 30, y: NetTestKit.ElfY);
        SetLevel10(kit, leader);
        SetLevel10(kit, mate);
        long baseLeader = leader.Exp;
        long baseMate = mate.Exp;

        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, 0, default));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, default));
        kit.World.ApplyNpcDamageOnStep(leader, mob, mob.MaxHp);
        Assert.True(mob.Dead);

        Assert.Equal(16, ExpGain(kit, leader, baseLeader));
        Assert.Equal(16, ExpGain(kit, mate, baseMate));
        Assert.Equal((long)(GremlinExp * KillRewardFormula.PartyBonus(2)), ExpGain(kit, leader, baseLeader) + ExpGain(kit, mate, baseMate));
    }

    [Fact]
    public async Task In_range_party_mate_without_damage_still_earns_exp_share()
    {
        var (kit, mob) = await SetupParallelAsync(simulationSeed: 1596);
        var (_, killer) = await kit.EnterAsync();
        var (_, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 30);
        kit.World.FormQuestParty(killer, mate);
        long baseMate = mate.Exp;
        mob.DamageBy[killer.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(killer, mob);

        Assert.True(ExpGain(kit, mate, baseMate) > 0);
        Assert.True(ExpGain(kit, killer, 0) > 0);
    }

    [Fact]
    public async Task Out_of_range_party_mate_earns_no_exp_on_separate_test()
    {
        var (kit, mob) = await SetupParallelAsync(simulationSeed: 1597);
        var (_, near) = await kit.EnterAsync();
        var (_, far) = await kit.EnterAsync(x: NetTestKit.ElfX + ZoneWorld.QuestPartyRange + 200);
        kit.World.FormQuestParty(near, far);
        long baseFar = far.Exp;
        mob.DamageBy[near.ObjectId] = 500;
        mob.DamageBy[far.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(near, mob);

        Assert.Equal(0, ExpGain(kit, far, baseFar));
        Assert.Equal(GremlinExp, ExpGain(kit, near, 0));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public async Task Membership_catalog_parallel_stress_200_iterations_with_join_leave_churn()
    {
        const int iterations = 200;
        for (int i = 0; i < iterations; i++)
            await StressIterationAsync(i);
    }

    static async Task StressIterationAsync(int seed)
    {
        var (kit, mob) = await SetupParallelAsync(simulationSeed: 10_000 + seed);
        var (leaderS, leader) = await kit.EnterAsync();
        var (mateS, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 20 + (seed % 50));
        var (thirdS, third) = await kit.EnterAsync(x: NetTestKit.ElfX + 80);
        SetLevel10(kit, leader);
        SetLevel10(kit, mate);

        using var shutdown = new CancellationTokenSource();
        kit.World.StartSimulation(shutdown.Token);

        if (seed % 3 == 0)
        {
            Assert.Null(await kit.World.ExecuteAsync(leaderS, new PartyInviteCommand(mate.ObjectId, 0), default));
            Assert.Null(await kit.World.ExecuteAsync(mateS, new PartyAnswerCommand(leader.ObjectId, 1), default));
        }
        else
            kit.World.FormQuestParty(leader, mate);

        bool mateLeftParty = false;
        if (seed % 5 == 0)
        {
            Assert.Null(await kit.World.ExecuteAsync(leaderS, new PartyInviteCommand(third.ObjectId, 0), default));
            Assert.Null(await kit.World.ExecuteAsync(thirdS, new PartyAnswerCommand(leader.ObjectId, 1), default));
            Assert.Null(await kit.World.TryPartyLeaveAsync(mateS, default));
            mateLeftParty = true;
        }

        if (seed % 7 == 0 && !mateLeftParty)
            Assert.Null(await kit.World.ExecuteAsync(leaderS, new PartyChangeLeaderCommand(mate.ObjectId), default));

        mob = await RefreshMobAsync(kit);
        long baseLeader = leader.Exp;
        long baseMate = mate.Exp;
        kit.World.ApplyNpcDamageOnStep(leader, mob, mob.MaxHp);

        Assert.True(ExpGain(kit, leader, baseLeader) > 0);
        if (!mateLeftParty)
            Assert.True(ExpGain(kit, mate, baseMate) > 0);
        else
            Assert.Equal(0, ExpGain(kit, mate, baseMate));

        await shutdown.CancelAsync();
    }

    static async Task<ZoneEntity> RefreshMobAsync(NetTestKit kit)
    {
        Assert.True(kit.World.TryGetEntityById(GremlinNpcId, out var mob));
        if (mob.Dead)
        {
            kit.Now = kit.Now.AddMinutes(5);
            kit.World.AdvanceSpawnSystem();
            kit.Now = kit.Now.AddSeconds(60);
            kit.World.AdvanceSpawnSystem();
            Assert.True(kit.World.TryGetEntityById(GremlinNpcId, out mob));
            Assert.False(mob.Dead);
        }

        await Task.CompletedTask;
        return mob;
    }
}