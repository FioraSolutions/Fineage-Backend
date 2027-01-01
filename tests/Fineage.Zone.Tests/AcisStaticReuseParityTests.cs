using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1044 PR C: aCis <c>staticReuse</c> reuse scaling and spirit-shot charge retention.</summary>
public sealed class AcisStaticReuseParityTests
{
    const int MobId = 9_301_044;
    const int Heal = 1011;
    const int Invocation = 1430;
    const int ItemSolarFlare = 3170;
    const int NoGradeSpiritshot = 2509;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["static-reuse-1044"] = new("static-reuse-1044", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10)
            ])
        });

    /// <summary>aCis beginCast: non-static reuse = base × 333 / mAtkSpd (no separate helper).</summary>
    static int AcisExpectedScaledReuseMs(int baseMs, int mAtkSpd) =>
        (int)(baseMs * 333d / Math.Max(1, mAtkSpd));

    [Fact]
    public void Catalog_static_and_dynamic_reuse_flags_match_pinned_acis_xml()
    {
        var game = GameData.LoadDefault();
        var invocation = game.Skills.Require(Invocation);
        var heal = game.Skills.Require(Heal);
        var flare = game.Skills.Require(ItemSolarFlare);
        Assert.True(invocation.StaticReuse);
        Assert.True(flare.StaticReuse);
        Assert.False(heal.StaticReuse);
    }

    [Theory]
    [InlineData(10_000, 500, false, 6660)]
    [InlineData(10_000, 500, true, 10_000)]
    [InlineData(900_000, 625, true, 900_000)]
    public void AcisSkillReuseMs_matches_pinned_beginCast_formula(
        int baseMs, int mAtkSpd, bool staticReuse, int expected)
    {
        int got = ZoneCombat.AcisSkillReuseMs(baseMs, magic: true, staticReuse, mAtkSpd, pAtkSpd: 333);
        Assert.Equal(expected, got);
    }

    [Fact]
    public async Task Dynamic_reuse_skill_scales_with_matkspd_static_reuse_uses_catalog_delay()
    {
        var game = GameData.LoadDefault();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "static-reuse-1044");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[Heal] = 1;
        player.KnownSkills[Invocation] = 1;
        player.CurMp = player.MaxMp = 5000;
        int mAtkSpd = kit.World.PlayerStats(player).MAtkSpd;

        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        long healReuse = player.SkillReuseUntilMs[Heal] - now;
        int healBase = game.Skills.Require(Heal).ReuseDelayMsAt(1);
        Assert.Equal(AcisExpectedScaledReuseMs(healBase, mAtkSpd), (int)healReuse);

        kit.Now = kit.Now.AddMilliseconds(healReuse + 1);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        now = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, Invocation, player.ObjectId, CancellationToken.None));
        long invReuse = player.SkillReuseUntilMs[Invocation] - now;
        Assert.Equal(game.Skills.Require(Invocation).ReuseDelayMsAt(1), (int)invReuse);
    }

    [Fact]
    public async Task Static_reuse_magic_skill_retains_spiritshot_charge_after_effect()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "static-reuse-1044",
            combatRandom: new AlwaysHitRandom());
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[ItemSolarFlare] = 1;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(NoGradeSpiritshot, per * 5);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, NoGradeSpiritshot, true, CancellationToken.None));
        int stack = bag.FindByItemId(NoGradeSpiritshot)!.Count;
        Assert.True(player.SpiritshotCharge > 0);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, ItemSolarFlare, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(15);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.SpiritshotCharge > 0, "staticReuse keeps spirit charge after effect");
        Assert.Equal(stack, bag.FindByItemId(NoGradeSpiritshot)!.Count);
    }

    [Fact]
    public async Task Dynamic_reuse_magic_skill_discharges_and_recharges_spiritshot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "static-reuse-1044",
            combatRandom: new AlwaysHitRandom());
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[Heal] = 1;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(NoGradeSpiritshot, per * 5);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, NoGradeSpiritshot, true, CancellationToken.None));
        int stack = bag.FindByItemId(NoGradeSpiritshot)!.Count;
        Assert.Null(await kit.World.TrySkillUseAsync(session, Heal, player.ObjectId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(12);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.SpiritshotCharge > 0, "auto spirit recharges after discharge");
        Assert.Equal(stack - per, bag.FindByItemId(NoGradeSpiritshot)!.Count);
    }

    sealed class AlwaysHitRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }
}