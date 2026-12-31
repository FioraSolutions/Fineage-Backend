using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Rewards;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude C6 kill reward parity (#1609): production <see cref="KillRewardFormula"/> vs an independent
/// pinned-oracle reimplementation (not shared with <c>Fineage.QaBots</c>).
/// </summary>
public sealed class AcisKillRewardTests
{
    const int GremlinExp = 29;
    const int GremlinSp = 2;
    const int MobId = 9_600_001;

    /// <summary>Duplicate of <c>PinnedAcisKillRewardFormulas</c> for regression tests only.</summary>
    static (int Exp, int Sp) OracleExpAndSp(
        int levelDiff, long rewardExp, int rewardSp, long damage, long totalDamage)
    {
        if (damage <= 0 || totalDamage <= 0)
            return (0, 0);
        if (levelDiff < -5)
            levelDiff = -5;
        double xp = rewardExp * (double)damage / totalDamage;
        double sp = rewardSp * (double)damage / totalDamage;
        if (levelDiff > 5)
        {
            double pow = Math.Pow(5.0 / 6.0, levelDiff - 5);
            xp *= pow;
            sp *= pow;
        }

        if (xp <= 0)
            return (0, 0);
        if (sp <= 0)
            sp = 0;
        return ((int)xp, (int)sp);
    }

    static void AssertMatchesOracle(int killer, int victim, long exp, int sp, long damage, long total) =>
        Assert.Equal(
            OracleExpAndSp(killer - victim, exp, sp, damage, total),
            KillRewardFormula.CalculateExpAndSp(killer, victim, exp, sp, damage, total));

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void Level_gap_ladder_matches_oracle(int levelDiff)
    {
        const long rewardExp = 600;
        const int rewardSp = 60;
        AssertMatchesOracle(10 + levelDiff, 10, rewardExp, rewardSp, 100, 100);
    }

    [Fact]
    public void Fractional_damage_share_truncates_at_cast()
    {
        var result = KillRewardFormula.CalculateExpAndSp(12, 10, 1000, 100, 250, 1000);
        Assert.Equal((250, 25), result);
        AssertMatchesOracle(12, 10, 1000, 100, 250, 1000);
    }

    [Fact]
    public void Decimal_zero_check_before_int_cast_keeps_sp_when_xp_is_positive_fraction()
    {
        Assert.Equal((0, 3), KillRewardFormula.CalculateExpAndSp(5, 5, 2, 16, 1, 5));
        Assert.Equal(OracleExpAndSp(0, 2, 16, 1, 5), KillRewardFormula.CalculateExpAndSp(5, 5, 2, 16, 1, 5));
    }

    [Fact]
    public void Diff_below_minus_five_clamps_without_extra_bonus()
    {
        Assert.Equal(
            KillRewardFormula.CalculateExpAndSp(5, 10, 1000, 10, 100, 100),
            KillRewardFormula.CalculateExpAndSp(1, 10, 1000, 10, 100, 100));
    }

    [Fact]
    public void Rated_template_applies_before_penalty_like_acis_getExpReward()
    {
        (long ratedExp, int ratedSp) = KillRewardFormula.ApplyNpcRewardRates(GremlinExp, GremlinSp, 2, 2);
        Assert.Equal(58, ratedExp);
        Assert.Equal(4, ratedSp);
        Assert.Equal((27, 1), KillRewardFormula.CalculateExpAndSp(10, 1, ratedExp, ratedSp, 100, 100));
    }

    static SpawnCatalog GremlinMap(int mobLevel = 1, int maxHp = 200) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["acis_gap"] = new("acis_gap", true,
            [
                new SpawnNpcDefinition(MobId, 96000, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, maxHp,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: mobLevel, Exp: GremlinExp, Sp: GremlinSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static List<SystemMessageMsg> KillNotices(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(args => Assert.IsType<SystemMessageMsg>(args[1]))
            .Where(m => m.Id == ZoneWorld.KillRewardMessageId)
            .ToList();

    [Fact]
    public async Task Level_10_solo_gremlin_pays_penalized_13_0_with_system_message()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(), "acis_gap");
        var (_, player) = await kit.EnterAsync();
        player.Level = 10;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        long baseline = player.Exp;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.DamageBy[player.ObjectId] = 100;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(13, player.Exp - baseline);
        Assert.Equal(0, player.Sp);
        var notice = Assert.Single(KillNotices(rec));
        Assert.Equal(["13", "0"], notice.Params);
    }

    [Fact]
    public async Task Rate_two_folded_into_template_before_gap_penalty()
    {
        var rates = new ZoneRates { RateXp = 2, RateSp = 2 };
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(), "acis_gap", rates: rates);
        var (_, player) = await kit.EnterAsync();
        player.Level = 10;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        long baseline = player.Exp;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.DamageBy[player.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(27, player.Exp - baseline);
        Assert.Equal(1, player.Sp);
    }

    [Fact]
    public async Task Player_much_lower_than_mob_still_earns_exp_without_mobius_cutoff()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(mobLevel: 50), "acis_gap");
        var (_, player) = await kit.EnterAsync();
        player.Level = 5;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(5);
        long baseline = player.Exp;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.DamageBy[player.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.True(player.Exp - baseline > 0);
    }

    const int SummonKat = 1111;

    [Fact]
    public async Task Servitor_penalty_applies_after_acis_gap_penalty()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(), "acis_gap");
        var (_, player) = await kit.EnterAsync();
        player.Level = 10;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        kit.World.SpawnServitor(player, SummonKat, 1);
        long baseline = player.Exp;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.DamageBy[player.ObjectId] = 100;

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.Equal(9, player.Exp - baseline);
    }

    [Fact]
    public async Task Overhit_bonus_uses_gap_penalized_base()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(maxHp: 500), "acis_gap");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 100;
        mob.Aggro ??= new ZoneNpcAggroPayload();
        mob.Aggro.OverhitArmed = true;

        var (_, player) = await kit.EnterAsync();
        player.Level = 10;
        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        long baseline = player.Exp;

        kit.World.ApplyNpcDamageOnStep(player, mob, 200);

        const int baseExp = 13;
        long bonus = OverhitRewardFormula.BonusExp(baseExp, 100, mob.MaxHp);
        Assert.Equal(baseline + baseExp + bonus, player.Exp);
    }

    [Fact]
    public async Task Party_splits_penalized_pool_by_level_squared()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, GremlinMap(), "acis_gap");
        var (_, high) = await kit.EnterAsync();
        var (_, low) = await kit.EnterAsync(x: NetTestKit.ElfX + 50);
        high.Level = 10;
        high.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(10);
        low.Level = 5;
        low.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(5);
        long baseHigh = high.Exp;
        long baseLow = low.Exp;
        kit.World.FormQuestParty(high, low);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.DamageBy[high.ObjectId] = 600;
        mob.DamageBy[low.ObjectId] = 400;

        kit.World.ApplyQuestKillReward(high, mob);

        int pool = KillRewardFormula.CalculateExpAndSp(10, 1, GremlinExp, GremlinSp, 1000, 1000).Exp;
        double pooled = pool * KillRewardFormula.PartyBonus(2);
        long sqSum = 10L * 10 + 5L * 5;
        Assert.Equal((long)Math.Round(pooled * 100 / sqSum), high.Exp - baseHigh);
        Assert.Equal((long)Math.Round(pooled * 25 / sqSum), low.Exp - baseLow);
    }
}