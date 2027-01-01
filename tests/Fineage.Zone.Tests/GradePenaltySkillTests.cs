using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis C6 grade penalty folded via <see cref="ZoneWorld"/> <c>FoldExpertisePenalty</c>
/// (pinned PcStat expertise hooks). Skill 4267 is marker-only in <c>skill-passives.json</c>.
/// </summary>
public sealed class GradePenaltySkillTests
{
    const float ElfDexBonus = 1.15f;
    const int DGradeWeaponId = 69;
    const int SpearWithSa = 15;
    const int SpearSaSkillId = 3599;

    static async Task<(NetTestKit Kit, ZoneEntity Player)> SetupAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 18);
        WeightPenaltyWorldTests.StripToPaperdoll(player);
        kit.World.RefreshWeightPenalty(player);
        Assert.Equal(0, player.WeightPenaltyLevel);
        return (kit, player);
    }

    static (float Run, double MAtkSpd, double Evasion, double Accuracy) Folded(
        NetTestKit kit, ZoneEntity player)
    {
        var mods = kit.World.PlayerStatMods(player);
        return (kit.World.RunSpeedStat(player, mods),
            mods.Apply(CombatStat.MAtkSpd, 333d),
            mods.Apply(CombatStat.Evasion, 100d),
            mods.Apply(CombatStat.Accuracy, 100d));
    }

    [Fact]
    public void Skill_4267_catalog_has_no_stat_funcs()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        Assert.True(passives.TryGet(GradePenalty.SkillId, out var effect));
        Assert.Empty(effect.Funcs);
    }

    [Fact]
    public async Task Level_zero_leaves_stats_untouched()
    {
        var (kit, player) = await SetupAsync();
        float baseRun = player.BaseRunSpeed * ElfDexBonus;
        var at = Folded(kit, player);
        Assert.Equal(baseRun, at.Run, 3);
        Assert.Equal(333d, at.MAtkSpd, 3);
        Assert.Equal(100d, at.Evasion, 3);
        Assert.Equal(100d, at.Accuracy, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Armor_piece_count_scales_run_cast_and_evasion_per_acis(int pieces)
    {
        var (kit, player) = await SetupAsync();
        float baseRun = player.BaseRunSpeed * ElfDexBonus;
        player.WeaponGradePenalty = 0;
        player.ArmorGradePenalty = pieces;
        ZoneWorld.InvalidatePlayerStatModsCache(player);

        double factor = GradePenalty.ArmorSpeedMultiplier(pieces);
        var at = Folded(kit, player);
        Assert.Equal(baseRun * (float)factor, at.Run, 2);
        Assert.Equal(333d * factor, at.MAtkSpd, 3);
        Assert.Equal(100d - GradePenalty.ArmorEvasionSub(pieces), at.Evasion, 3);
        Assert.Equal(100d, at.Accuracy, 3);
    }

    [Fact]
    public async Task Weapon_penalty_subtracts_twenty_accuracy()
    {
        var (kit, player) = await SetupAsync();
        player.WeaponGradePenalty = 1;
        player.ArmorGradePenalty = 0;
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        var at = Folded(kit, player);
        Assert.Equal(80d, at.Accuracy, 3);
    }

    [Fact]
    public async Task Wearing_out_of_grade_gear_recomputes_live_speed()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        WeightPenaltyWorldTests.StripToPaperdoll(player);
        float clean = player.RunSpeed;

        Assert.Null(await kit.World.TryGiveItemAsync(session, DGradeWeaponId, 1, CancellationToken.None));
        int weapon = player.Inventory!.FindByItemId(DGradeWeaponId)!.ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(session, weapon, CancellationToken.None));

        Assert.Equal(1, player.WeaponGradePenalty);
        Assert.Equal(80d, kit.World.PlayerStatMods(player).Apply(CombatStat.Accuracy, 100d), 3);
        Assert.True(player.RunSpeed <= clean + 0.01f);
    }

    [Fact]
    public async Task Unequipping_clears_penalty_and_accuracy()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        WeightPenaltyWorldTests.StripToPaperdoll(player);

        Assert.Null(await kit.World.TryGiveItemAsync(session, DGradeWeaponId, 1, CancellationToken.None));
        int weapon = player.Inventory!.FindByItemId(DGradeWeaponId)!.ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(session, weapon, CancellationToken.None));

        var worn = player.Inventory.Find(weapon);
        Assert.NotNull(worn!.EquippedSlot);
        Assert.Null(await kit.World.TryUnequipItemAsync(session, (int)worn.EquippedSlot.Value, CancellationToken.None));

        Assert.Equal(0, player.WeaponGradePenalty);
        Assert.Equal(100d, kit.World.PlayerStatMods(player).Apply(CombatStat.Accuracy, 100d), 3);
    }

    [Fact]
    public async Task Level_twenty_learning_expertise_clears_d_grade_weapon_penalty()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.Level = 19;
        WeightPenaltyWorldTests.StripToPaperdoll(player);

        Assert.Null(await kit.World.TryGiveItemAsync(session, DGradeWeaponId, 1, CancellationToken.None));
        int weapon = player.Inventory!.FindByItemId(DGradeWeaponId)!.ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(session, weapon, CancellationToken.None));
        Assert.Equal(1, player.WeaponGradePenalty);

        player.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(20);
        player.Level = 19;
        kit.World.ApplyQuestExp(player, 1, 0);

        Assert.Equal(20, player.Level);
        Assert.Equal(0, player.WeaponGradePenalty);
        Assert.True(player.KnownSkills.ContainsKey(Expertise.SkillId));
    }

    [Fact]
    public async Task Weapon_sa_is_stripped_while_penalized_and_returns_when_clear()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        WeightPenaltyWorldTests.StripToPaperdoll(player);

        Assert.Null(await kit.World.TryGiveItemAsync(session, SpearWithSa, 1, CancellationToken.None));
        int obj = player.Inventory!.FindByItemId(SpearWithSa)!.ObjectId;
        Assert.Null(await kit.World.TryUseItemAsync(session, obj, CancellationToken.None));

        player.WeaponGradePenalty = 1;
        kit.World.RefreshGearSkills(player);
        Assert.False(player.GearSkills.ContainsKey(SpearSaSkillId));

        player.WeaponGradePenalty = 0;
        kit.World.RefreshGearSkills(player);
        Assert.True(player.GearSkills.ContainsKey(SpearSaSkillId));
    }
}