using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class OrderedStatEntityTests
{
    [Fact]
    public async Task Mob_p_def_and_accuracy_debuff_lower_folded_stats()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        kit.World.SpawnQuestNpcNear(player, 20001, player.X + 50, player.Y, player.Z, [20001]);
        var mob = kit.World.FindNpcByTemplate(20001)!;
        int basePDef = (int)kit.World.StatMods(mob).Apply(CombatStat.PDef, mob.PDef);
        double baseAcc = ZoneCombat.RoundedAccuracy(
            kit.World.StatMods(mob).Apply(CombatStat.Accuracy, ZoneCombat.NpcAccuracyBase(mob.Dex, mob.Level)));
        ZoneAbnormals.Apply(mob.Abnormals, 122, 1, 120, kit.Now.ToUnixTimeMilliseconds(), 1);
        ZoneAbnormals.Apply(mob.Abnormals, 1222, 1, 120, kit.Now.ToUnixTimeMilliseconds(), 1);
        int debuffPDef = (int)kit.World.StatMods(mob).Apply(CombatStat.PDef, mob.PDef);
        double debuffAcc = ZoneCombat.RoundedAccuracy(
            kit.World.StatMods(mob).Apply(CombatStat.Accuracy, ZoneCombat.NpcAccuracyBase(mob.Dex, mob.Level)));
        Assert.True(debuffPDef < basePDef);
        Assert.True(debuffAcc < baseAcc);
    }

    [Fact]
    public async Task Summon_p_atk_buff_raises_folded_stat()
    {
        const int SummonKat = 1111;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[SummonKat] = 1;
        var summon = kit.World.SpawnServitor(player, SummonKat, 1)!;
        var tpl = kit.Game.Skills.Require(1261);
        Assert.True(tpl.TryLevelData(1, out var lv));
        double bare = kit.World.StatMods(summon).Apply(CombatStat.PAtk, summon.PAtk);
        Assert.True(kit.World.ApplyAbnormalFromSkill(tpl, lv!, summon, force: true));
        double buffed = kit.World.StatMods(summon).Apply(CombatStat.PAtk, summon.PAtk);
        Assert.True(buffed > bare);
    }

    [Fact]
    public async Task Player_weight_grade_death_penalties_still_fold_on_ordered_p_def()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        int clean = kit.World.PlayerStats(player).PDef;
        player.WeightPenaltyLevel = 3;
        player.DeathPenaltyLevel = 3;
        int penalized = kit.World.PlayerStats(player).PDef;
        Assert.True(penalized < clean);
    }

    [Fact]
    public async Task Critical_chance_137_delta_scales_with_weapon_crit_sword_vs_dagger()
    {
        const int CriticalChance = 137;
        const int ShortSword = 1;
        const int Dagger = 10;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);

        async Task<int> Delta(int weaponId)
        {
            var (_, p) = await kit.EnterAsync(classId: 0, level: 40);
            p.Inventory!.Equip(p.Inventory.Add(weaponId));
            kit.World.RefreshGearSkills(p);
            int bare = kit.World.PlayerStats(p).CritRate;
            p.KnownSkills[CriticalChance] = 3;
            ZoneWorld.InvalidatePlayerStatModsCache(p);
            return kit.World.PlayerStats(p).CritRate - bare;
        }

        int swordDelta = await Delta(ShortSword);
        int daggerDelta = await Delta(Dagger);
        Assert.True(swordDelta > 0 && daggerDelta > 0);
        Assert.NotEqual(swordDelta, daggerDelta);
        Assert.Equal(swordDelta * 12, daggerDelta * 8, tolerance: 8);
    }

    [Fact]
    public async Task Esprit_regen_tick_bonus_only_while_running()
    {
        const int Esprit = 171;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);

        async Task<double> RunningHpRate(bool withEsprit)
        {
            var (_, p) = await kit.EnterAsync(classId: 0, level: 40);
            if (withEsprit)
                p.KnownSkills[Esprit] = 8;
            p.Sitting = false;
            p.MoveActive = true;
            p.Running = true;
            ZoneWorld.InvalidatePlayerStatModsCache(p);
            return kit.World.RegenRate(p).Hp;
        }

        double without = await RunningHpRate(withEsprit: false);
        double with = await RunningHpRate(withEsprit: true);
        Assert.True(with > without, $"Esprit running rate {with} vs bare {without}");

        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[Esprit] = 8;
        player.Sitting = false;
        player.MoveActive = true;
        player.Running = true;
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        int half = player.MaxHp / 2;
        player.CurHp = half;
        player.RegenCarryHp = 0;
        await kit.World.RunRegenTickAsync(CancellationToken.None);
        int healedRunning = player.CurHp - half;

        Assert.True(healedRunning > 0, "regen tick applied while running with Esprit");

        player.MoveActive = false;
        player.Running = false;
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        double standingRateWithSkillLearned = kit.World.RegenRate(player).Hp;
        var (_, bareStanding) = await kit.EnterAsync(classId: 0, level: 40);
        bareStanding.Sitting = false;
        bareStanding.MoveActive = false;
        bareStanding.Running = false;
        double standingWithoutEsprit = kit.World.RegenRate(bareStanding).Hp;
        Assert.Equal(standingWithoutEsprit, standingRateWithSkillLearned, precision: 3);
    }
}