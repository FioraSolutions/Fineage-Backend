using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Rewards;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius over-hit EXP bonus (#1048 EXP/SP slice): <c>Attackable.setOverhitValues</c> +
/// <c>calculateOverhitExp</c> (<c>Attackable.java:1237-1405</c>).
/// </summary>
public sealed class OverhitRewardTests
{
    const int MobId = 9_510_001;
    const long MobExp = 10_000;
    const int MobSp = 100;

    static SpawnCatalog Map(int maxHp) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["overhit"] = new("overhit", true,
            [
                new SpawnNpcDefinition(MobId, 95000 + 2, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, maxHp,
                    1f, 1f, 60, 0, "", "Monster",
                    Level: 10, Exp: MobExp, Sp: MobSp,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    [Theory]
    [InlineData(10_000, 100, 200, 10_000, 100)]
    [InlineData(10_000, 100, 400, 10_000, 300)]
    [InlineData(10_000, 50, 100, 5_000, 25)]
    public void Bonus_exp_matches_mobius_cap(int maxHp, int curHp, int damage, long baseExp, long wantBonus) =>
        Assert.Equal(wantBonus, OverhitRewardFormula.BonusExp(baseExp, -(curHp - damage), maxHp));

    [Fact]
    public async Task Killing_hit_with_excess_damage_grants_bonus_exp_and_over_hit_message()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(1_000), "overhit");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 100;
        mob.Aggro ??= new ZoneNpcAggroPayload();
        mob.Aggro.OverhitArmed = true;

        var (_, player) = await kit.EnterAsync();
        long expBefore = player.Exp;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        kit.World.ApplyNpcDamageOnStep(player, mob, 200);

        Assert.Equal(expBefore + MobExp + OverhitRewardFormula.BonusExp(MobExp, 100, mob.MaxHp), player.Exp);
        Assert.Equal(MobSp, player.Sp);
        Assert.Contains(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => Assert.IsType<Fineage.Protocol.SystemMessageMsg>(c[1]).Id == ZoneWorld.OverHitMessageId);
    }

    [Fact]
    public async Task Non_killing_over_hit_clears_armed_state_without_bonus()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(1_000), "overhit");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 500;
        mob.Aggro ??= new ZoneNpcAggroPayload();
        mob.Aggro.OverhitArmed = true;

        var (_, player) = await kit.EnterAsync();
        long expBefore = player.Exp;
        kit.World.ApplyNpcDamageOnStep(player, mob, 200);
        Assert.False(mob.Dead);
        Assert.False(mob.Aggro!.OverhitArmed);
        Assert.Equal(0, mob.Aggro.OverhitAttackerObjectId);
        Assert.Equal(expBefore, player.Exp);

        kit.World.ApplyNpcDamageOnStep(player, mob, 500);
        Assert.Equal(expBefore + MobExp, player.Exp);
    }

    [Fact]
    public async Task Non_lethal_then_lethal_after_rearm_grants_overhit_bonus()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(1_000), "overhit");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 500;
        mob.Aggro ??= new ZoneNpcAggroPayload();
        mob.Aggro.OverhitArmed = true;

        var (_, player) = await kit.EnterAsync();
        long expBefore = player.Exp;
        kit.World.ApplyNpcDamageOnStep(player, mob, 200);
        Assert.False(mob.Dead);
        Assert.False(mob.Aggro!.OverhitArmed);

        mob.Aggro.OverhitArmed = true;
        mob.CurHp = 100;
        kit.World.ApplyNpcDamageOnStep(player, mob, 200);
        Assert.Equal(expBefore + MobExp + OverhitRewardFormula.BonusExp(MobExp, 100, mob.MaxHp), player.Exp);
    }

    [Fact]
    public async Task Party_pool_includes_over_hit_bonus_before_level_split()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(1_000), "overhit");
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        mob.CurHp = 100;
        mob.Aggro ??= new ZoneNpcAggroPayload();
        mob.Aggro.OverhitArmed = true;

        var (_, leader) = await kit.EnterAsync();
        var (_, mate) = await kit.EnterAsync(x: NetTestKit.ElfX + 5);
        kit.World.FormQuestParty(Fineage.Game.Services.PartyDistributionType.FindersKeepers, leader, mate);

        long leaderBefore = leader.Exp;
        long mateBefore = mate.Exp;
        kit.World.ApplyNpcDamageOnStep(leader, mob, 200);

        long bonus = OverhitRewardFormula.BonusExp(MobExp, 100, mob.MaxHp);
        long total = (long)Math.Round((MobExp + bonus) * KillRewardFormula.PartyBonus(2));
        long lSq = (long)leader.Level * leader.Level;
        long mSq = (long)mate.Level * mate.Level;
        Assert.Equal(leaderBefore + total * lSq / (lSq + mSq), leader.Exp);
        Assert.Equal(mateBefore + total * mSq / (lSq + mSq), mate.Exp);
    }
}