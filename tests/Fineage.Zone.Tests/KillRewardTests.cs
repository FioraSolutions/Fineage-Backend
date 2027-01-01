using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Zone.Drops;
using Fineage.Zone.Net;
using Fineage.Zone.Rewards;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;
using Fineage.Protocol;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>L2Attackable.calculateRewards</c> damage share and party split (<c>Party.BONUS_EXP_SP</c>).
/// </summary>
public sealed class KillRewardTests
{
    const int MobId = 9_500_001;
    const long MobExp = 1000;
    const int MobSp = 100;
    const int SummonKat = 1111;

    static SpawnCatalog Map(int level = 1) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["reward"] = new("reward", true,
            [
                new SpawnNpcDefinition(MobId, 95000 + 1, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 200,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: level, Exp: MobExp, Sp: MobSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneEntity Mob, NetBridgeRecorder Rec)> SetupAsync(int level = 1)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(level), "reward");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await Task.CompletedTask;
        return (kit, mob, rec);
    }

    const int IdempotenceMobId = MobiusDropTestSeed.TrainingHallGremlinNpcId;

    /// <summary>One-HP Gremlin with a real Mobius droplist and the reward row, so a death rolls loot and XP/SP.</summary>
    static SpawnCatalog IdempotenceMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["idempotence"] = new("idempotence", true,
            [
                new SpawnNpcDefinition(IdempotenceMobId, IdempotenceMobId, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 1,
                    1f, 1f, 1, 0, "", "Monster",
                    Level: 1, Exp: MobExp, Sp: MobSp, PAtk: 1, PDef: 1, MAtk: 1, MDef: 1,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneEntity Mob, NetBridgeRecorder Rec)> IdempotenceSetupAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, IdempotenceMap(), "idempotence", dropRandom: new Random(MobiusDropTestSeed.DefaultSeed));
        Assert.True(kit.World.TryGetEntityById(IdempotenceMobId, out var mob));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await Task.CompletedTask;
        return (kit, mob, rec);
    }

    [Fact]
    public async Task Repeated_damage_in_the_same_tick_rolls_one_drop_and_pays_rewards_once()
    {
        var (kit, mob, rec) = await IdempotenceSetupAsync();
        var (_, first) = await kit.EnterAsync();
        var (_, second) = await kit.EnterAsync(x: NetTestKit.ElfX + 10);

        // Two damage sources in one simulation tick. The second one reaches a corpse and must not re-enter the
        // death transition (Mobius Creature.doDie: "killing is only possible one time").
        kit.World.ApplyNpcDamageOnStep(first, mob, 100);
        kit.World.ApplyNpcDamageOnStep(second, mob, 100);

        Assert.True(mob.Dead);
        Assert.Equal(0, mob.CurHp);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDie)));
        var loot = Assert.Single(kit.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.Loot).Transaction;
        Assert.Equal((first.ObjectId, IdempotenceMobId), (loot.CausedBy, loot.Reference));
        Assert.Equal(MobExp, first.Exp + second.Exp);
        Assert.Equal(MobSp, first.Sp + second.Sp);

        // One corpse lifecycle: decay despawns once and the spawn slot comes back alive.
        kit.Now = kit.Now.AddMinutes(10);
        kit.World.AdvanceSpawnSystem();
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutEntityDespawn)));
        // Decay schedules the respawn at now + RespawnDelaySeconds; the spawn stage needs the next tick to bring it back.
        kit.Now = kit.Now.AddSeconds(5);
        kit.World.AdvanceSpawnSystem();
        Assert.True(kit.World.TryGetEntityById(IdempotenceMobId, out var respawned));
        Assert.False(respawned.Dead);
        Assert.True(respawned.CurHp > 0);
    }

    [Fact]
    public async Task Queued_melee_after_another_killer_does_not_deal_a_second_death()
    {
        var (kit, mob, rec) = await IdempotenceSetupAsync();
        var (swingSession, _) = await kit.EnterAsync();
        var (_, finisher) = await kit.EnterAsync(x: NetTestKit.ElfX + 10);

        // Queue the swing while the mob is alive (the hit lands at hitTime, not at the attack packet), then let
        // another source kill the mob before the melee stage resolves the queued hit in this same tick.
        Assert.Null(await kit.World.TrySelectTargetAsync(swingSession, IdempotenceMobId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(swingSession, IdempotenceMobId, CancellationToken.None));
        kit.World.ApplyNpcDamageOnStep(finisher, mob, 100);

        kit.Now = kit.Now.AddSeconds(30);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(mob.Dead);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutDie)));
        Assert.Single(kit.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.Loot);
        Assert.Equal(MobExp, finisher.Exp);
        Assert.Equal(MobSp, finisher.Sp);
    }

    static List<SystemMessageMsg> KillNotices(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(args => Assert.IsType<SystemMessageMsg>(args[1]))
            .Where(message => message.Id == ZoneWorld.KillRewardMessageId)
            .ToList();

    [Fact]
    public async Task Solo_killer_takes_the_whole_template_reward()
    {
        var (kit, mob, rec) = await SetupAsync();
        var (_, player) = await kit.EnterAsync();
        mob.DamageBy[player.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(MobExp, player.Exp);
        Assert.Equal(MobSp, player.Sp);
        var notice = Assert.Single(KillNotices(rec));
        Assert.Equal(["1000", "100"], notice.Params);
    }

    [Fact]
    public async Task Damage_share_splits_the_reward_between_solo_attackers()
    {
        var (kit, mob, rec) = await SetupAsync();
        var (_, heavy) = await kit.EnterAsync();
        var (_, light) = await kit.EnterAsync(x: NetTestKit.ElfX + 200);
        mob.DamageBy[heavy.ObjectId] = 750;
        mob.DamageBy[light.ObjectId] = 250;

        kit.World.ApplyQuestKillReward(heavy, mob);

        // 75 % / 25 % of the template reward, not the last hit.
        Assert.Equal(750, heavy.Exp);
        Assert.Equal(250, light.Exp);
        Assert.Equal(75, heavy.Sp);
        Assert.Equal(25, light.Sp);
        Assert.Equal(2, KillNotices(rec).Count);
    }

    /// <summary>aCis L2Attackable.java:384-385 — dead party members are skipped before reward.</summary>
    [Fact]
    public async Task Dead_in_range_party_mate_earns_no_kill_exp()
    {
        var (kit, mob, _) = await SetupAsync();
        var (_, killer) = await kit.EnterAsync();
        var (_, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 50);
        kit.World.FormQuestParty(killer, mate);
        mate.Dead = true;
        mate.CurHp = 0;
        long baseMate = mate.Exp;
        mob.DamageBy[killer.ObjectId] = 1000;

        kit.World.ApplyQuestKillReward(killer, mob);

        Assert.Equal(0, mate.Exp - baseMate);
        Assert.Equal(MobExp, killer.Exp);
    }

    /// <summary>aCis Util.checkIfInRange(ALT_PARTY_RANGE, corpse, member, true) — vertical separation counts.</summary>
    [Fact]
    public async Task Party_mate_beyond_3D_vertical_range_earns_no_kill_exp()
    {
        var (kit, mob, _) = await SetupAsync();
        var (_, near) = await kit.EnterAsync();
        int zFar = near.Z + PartyLootDistributionAcisTests.PartyReachVerticalMargin;
        var (_, far) = await kit.EnterAsync(x: near.X + 10, y: near.Y, z: zFar);
        kit.World.FormQuestParty(near, far);
        long baseFar = far.Exp;
        mob.DamageBy[near.ObjectId] = 500;
        mob.DamageBy[far.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(near, mob);

        Assert.Equal(0, far.Exp - baseFar);
        Assert.Equal(MobExp, near.Exp);
    }

    [Fact]
    public async Task Attacker_out_of_party_range_gets_nothing()
    {
        var (kit, mob, rec) = await SetupAsync();
        var (_, near) = await kit.EnterAsync();
        var (_, far) = await kit.EnterAsync(x: NetTestKit.ElfX + ZoneWorld.QuestPartyRange + 100);
        mob.DamageBy[near.ObjectId] = 500;
        mob.DamageBy[far.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(near, mob);

        // The far hit is dropped from both the pool and the shares, so the near attacker takes it all.
        Assert.Equal(MobExp, near.Exp);
        Assert.Equal(0, far.Exp);
        Assert.Single(KillNotices(rec));
    }


    [Fact]
    public async Task Party_pool_takes_the_bonus_and_splits_by_level_squared()
    {
        var (kit, mob, rec) = await SetupAsync();
        var (_, leader) = await kit.EnterAsync();
        var (_, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        mate.Level = 2;
        mate.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(2);
        kit.World.FormQuestParty(leader, mate);
        mob.DamageBy[leader.ObjectId] = 700;
        mob.DamageBy[mate.ObjectId] = 300;

        kit.World.ApplyQuestKillReward(leader, mob);

        // aCis party bonus for 2 valid members is 1.30; the pool splits 1²:2² → 20 % / 80 %.
        long leaderExp = leader.Exp;
        long mateExp = mate.Exp - kit.Game.Classes.Experience.ExpToBeLevel(2);
        Assert.Equal(260, leaderExp);
        Assert.Equal(1040, mateExp);
        Assert.Equal(2, KillNotices(rec).Count);
    }

    [Fact]
    public async Task Party_member_too_far_below_the_top_level_is_cut_off()
    {
        var (kit, mob, _) = await SetupAsync(level: 30);
        var (_, leader) = await kit.EnterAsync();
        var (_, lowbie) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        leader.Level = 30;
        leader.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(30);
        lowbie.Level = 5;
        lowbie.Exp = kit.Game.Classes.Experience.ExpToBeLevel(5);
        kit.World.FormQuestParty(leader, lowbie);
        mob.DamageBy[leader.ObjectId] = 900;
        mob.DamageBy[lowbie.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(leader, mob);

        // PartyXpCutoffMethod = level, PartyXpCutoffLevel = 20: 30 - 5 is over the cutoff, the lowbie earns nothing.
        Assert.Equal(0, lowbie.Exp - kit.Game.Classes.Experience.ExpToBeLevel(5));
        Assert.True(leader.Exp > kit.Game.Classes.Experience.ExpToBeLevel(30));
    }

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(2, 1.30)]
    [InlineData(3, 1.39)]
    [InlineData(8, 1.67)]
    [InlineData(9, 1.71)]
    public void Party_bonus_for_valid_member_count_matches_acis_table(int validMembers, double expected)
    {
        Assert.Equal(expected, KillRewardFormula.PartyBonus(validMembers));
    }

    [Fact]
    public void Damage_share_formula_matches_acis_calculate_exp_and_sp()
    {
        Assert.Equal((1000, 100), KillRewardFormula.CalculateExpAndSp(24, 24, 1000, 100, 10, 10));
        Assert.Equal((500, 50), KillRewardFormula.CalculateExpAndSp(24, 24, 1000, 100, 5, 10));
        Assert.Equal((401, 40), KillRewardFormula.CalculateExpAndSp(95, 85, 1000, 100, 10, 10));
        Assert.Equal(1.71, KillRewardFormula.PartyBonus(12));
    }

    [Fact]
    public async Task Party_bonus_counts_only_level_valid_members()
    {
        var (kit, mob, _) = await SetupAsync(level: 25);
        var (_, leader) = await kit.EnterAsync();
        var (_, cutOff) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        leader.Level = 25;
        leader.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(25);
        cutOff.Level = 4;
        cutOff.Exp = kit.Game.Classes.Experience.ExpToBeLevel(4);
        kit.World.FormQuestParty(leader, cutOff);
        mob.DamageBy[leader.ObjectId] = 600;
        mob.DamageBy[cutOff.ObjectId] = 400;

        kit.World.ApplyQuestKillReward(leader, mob);

        // 25 - 4 > PartyXpCutoffLevel: cutOff is excluded — only one valid member, aCis bonus index 1 → 1.0.
        long leaderGain = leader.Exp - kit.Game.Classes.Experience.ExpToBeLevel(25);
        Assert.Equal(MobExp, leaderGain);
        Assert.Equal(0, cutOff.Exp - kit.Game.Classes.Experience.ExpToBeLevel(4));
    }

    [Fact]
    public async Task Party_member_at_exact_cutoff_level_still_shares_the_pool()
    {
        var (kit, mob, _) = await SetupAsync(level: 25);
        var (_, high) = await kit.EnterAsync();
        var (_, edge) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        high.Level = 25;
        high.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(25);
        edge.Level = 5;
        edge.Exp = kit.Game.Classes.Experience.ExpToBeLevel(5);
        kit.World.FormQuestParty(high, edge);
        mob.DamageBy[high.ObjectId] = 500;
        mob.DamageBy[edge.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(high, mob);

        // topLvl - edge.Level == 20 → still in the pool; 2-member bonus 1.30, split 25²:5².
        long highGain = high.Exp - kit.Game.Classes.Experience.ExpToBeLevel(25);
        long edgeGain = edge.Exp - kit.Game.Classes.Experience.ExpToBeLevel(5);
        Assert.Equal(1250, highGain);
        Assert.Equal(50, edgeGain);
        Assert.Equal((long)(MobExp * KillRewardFormula.PartyBonus(2)), highGain + edgeGain);
    }

    [Fact]
    public async Task Party_servitor_penalty_scales_only_that_members_exp_share()
    {
        var (kit, mob, _) = await SetupAsync();
        var (_, plain) = await kit.EnterAsync();
        var (_, tamer) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        kit.World.FormQuestParty(plain, tamer);
        kit.World.SpawnServitor(tamer, SummonKat, 1);
        mob.DamageBy[plain.ObjectId] = 500;
        mob.DamageBy[tamer.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(plain, mob);

        long plainGain = plain.Exp;
        long tamerGain = tamer.Exp;
        Assert.Equal(650, plainGain);
        Assert.Equal(455, tamerGain);
        Assert.Equal(Math.Round(plainGain * 0.7), tamerGain);
    }

    [Fact]
    public async Task Party_member_out_of_range_earns_nothing_even_in_the_same_party()
    {
        var (kit, mob, rec) = await SetupAsync();
        var (_, near) = await kit.EnterAsync();
        var (_, far) = await kit.EnterAsync(x: NetTestKit.ElfX + ZoneWorld.QuestPartyRange + 100);
        kit.World.FormQuestParty(near, far);
        mob.DamageBy[near.ObjectId] = 500;
        mob.DamageBy[far.ObjectId] = 500;

        kit.World.ApplyQuestKillReward(near, mob);

        Assert.Equal(MobExp, near.Exp);
        Assert.Equal(0, far.Exp);
        Assert.Single(KillNotices(rec));
    }

    [Fact]
    public async Task Party_of_three_valid_members_uses_aCis_bonus_for_three()
    {
        var (kit, mob, _) = await SetupAsync();
        var (_, a) = await kit.EnterAsync();
        var (_, b) = await kit.EnterAsync(x: NetTestKit.ElfX + 50);
        var (_, c) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        kit.World.FormQuestParty(a, b, c);
        mob.DamageBy[a.ObjectId] = 400;
        mob.DamageBy[b.ObjectId] = 300;
        mob.DamageBy[c.ObjectId] = 300;

        kit.World.ApplyQuestKillReward(a, mob);

        long totalGain = a.Exp + (b.Exp - kit.Game.Classes!.Experience.ExpToBeLevel(1)) +
                         (c.Exp - kit.Game.Classes.Experience.ExpToBeLevel(1));
        // Per-member Math.round leaves at most (n-1) exp dust vs the real pool.
        Assert.Equal(1389, totalGain);
        Assert.InRange(totalGain, (long)(MobExp * KillRewardFormula.PartyBonus(3)) - 2, (long)(MobExp * KillRewardFormula.PartyBonus(3)));
    }

    [Fact]
    public async Task Party_bonus_counts_only_in_range_members_not_entire_roster()
    {
        var (kit, mob, _) = await SetupAsync();
        var (_, near) = await kit.EnterAsync();
        var (_, far) = await kit.EnterAsync(x: NetTestKit.ElfX + ZoneWorld.QuestPartyRange + 100);
        kit.World.FormQuestParty(near, far);
        mob.DamageBy[near.ObjectId] = 1000;

        kit.World.ApplyQuestKillReward(near, mob);

        // One valid member → aCis rate index 1 → multiplier 1.0, not a two-member bonus.
        Assert.Equal(MobExp, near.Exp);
        Assert.Equal(0, far.Exp);
    }

    [Fact]
    public async Task Party_bonus_counts_only_level_valid_members_not_entire_roster()
    {
        var (kit, mob, _) = await SetupAsync(level: 30);
        var (_, leader) = await kit.EnterAsync();
        var (_, helper) = await kit.EnterAsync(x: NetTestKit.ElfX + 50);
        var (_, lowbie) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        leader.Level = 30;
        leader.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(30);
        helper.Level = 29;
        helper.Exp = kit.Game.Classes.Experience.ExpToBeLevel(29);
        lowbie.Level = 5;
        lowbie.Exp = kit.Game.Classes.Experience.ExpToBeLevel(5);
        kit.World.FormQuestParty(leader, helper, lowbie);
        mob.DamageBy[leader.ObjectId] = 500;
        mob.DamageBy[helper.ObjectId] = 500;
        mob.DamageBy[lowbie.ObjectId] = 0;

        kit.World.ApplyQuestKillReward(leader, mob);

        long leaderGain = leader.Exp - kit.Game.Classes.Experience.ExpToBeLevel(30);
        long helperGain = helper.Exp - kit.Game.Classes.Experience.ExpToBeLevel(29);
        Assert.Equal(0, lowbie.Exp - kit.Game.Classes.Experience.ExpToBeLevel(5));
        Assert.Equal((long)(MobExp * KillRewardFormula.PartyBonus(2)), leaderGain + helperGain);
    }

    [Fact]
    public async Task Party_with_different_levels_splits_pool_by_level_squared_under_aCis_bonus()
    {
        var (kit, mob, _) = await SetupAsync(level: 10);
        var (_, high) = await kit.EnterAsync();
        var (_, mid) = await kit.EnterAsync(x: NetTestKit.ElfX + 50);
        var (_, low) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        high.Level = 10;
        high.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        mid.Level = 7;
        mid.Exp = kit.Game.Classes.Experience.ExpToBeLevel(7);
        low.Level = 5;
        low.Exp = kit.Game.Classes.Experience.ExpToBeLevel(5);
        kit.World.FormQuestParty(high, mid, low);
        mob.DamageBy[high.ObjectId] = 400;
        mob.DamageBy[mid.ObjectId] = 300;
        mob.DamageBy[low.ObjectId] = 300;

        kit.World.ApplyQuestKillReward(high, mob);

        double pooled = MobExp * KillRewardFormula.PartyBonus(3);
        long sqSum = 10L * 10 + 7L * 7 + 5L * 5;
        long highGain = high.Exp - kit.Game.Classes.Experience.ExpToBeLevel(10);
        long midGain = mid.Exp - kit.Game.Classes.Experience.ExpToBeLevel(7);
        long lowGain = low.Exp - kit.Game.Classes.Experience.ExpToBeLevel(5);
        Assert.Equal(KillRewardFormula.Round(pooled * 100 / sqSum), highGain);
        Assert.Equal(KillRewardFormula.Round(pooled * 49 / sqSum), midGain);
        Assert.Equal(KillRewardFormula.Round(pooled * 25 / sqSum), lowGain);
    }
}
