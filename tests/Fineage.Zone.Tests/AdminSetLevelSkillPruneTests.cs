using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <c>//setlevel</c> must change level/stats without auto-learning the class NPC tree; <c>//setclass</c> still prunes
/// other professions. Delevel on <c>//setlevel</c> follows aCis <c>checkPlayerSkills</c> (level+9 slack; Expertise without the +9 margin).
/// </summary>
[Collection("Zone admin gate")]
public sealed class AdminSetLevelSkillPruneTests
{
    static readonly ZoneAdminPolicy KukAdmin = ZoneTestAdminPolicy.FromGrants(["KuK"]);
    const int BodyToMind = 1157;   // Necromancer/Sorcerer line only — never a Knight row
    const int PowerStrike = 3;     // Human Fighter NPC tree row (not autoGet)
    const int SpellsingerClass = 27;
    const int KnightClass = 4;

    static SkillListMsg LastSkillList(NetBridgeRecorder rec) =>
        Assert.IsType<SkillListMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutSkillList)).Last()[1]);

    static void AssertLastSkillListMatchesPlayer(WorldBench kit, BenchPlayer me)
    {
        var list = LastSkillList(kit.Rec);
        var expected = NetEnterWorldProjector.BuildSkills(me.Player, kit.Now().ToUnixTimeMilliseconds());
        Assert.Equal(expected.Skills.Length, list.Skills.Length);
        foreach (var row in expected.Skills)
        {
            var have = Assert.Single(list.Skills, s => s.SkillId == row.SkillId);
            Assert.Equal(row.Level, have.Level);
        }
    }

    [Fact]
    public async Task Setlevel_does_not_grant_npc_tree_skills()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuK", level: 1, classId: HumanClasses.Fighter);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 40"));

        Assert.False(me.Player.LearnedSkills.ContainsKey(PowerStrike),
            "setlevel must not persist NPC-tree rows the character did not buy at a trainer");
        Assert.False(me.Player.KnownSkills.ContainsKey(PowerStrike));
        Assert.Null(me.SavedRecord().LearnedSkills?.FirstOrDefault(s => s.SkillId == PowerStrike));
    }

    [Fact]
    public async Task Setlevel_grants_expertise_like_normal_level_up()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKExp", level: 1, classId: HumanClasses.Fighter);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 40"));

        int expected = Expertise.ForLevel(40);
        Assert.True(me.Player.KnownSkills.TryGetValue(Expertise.SkillId, out int rank));
        Assert.Equal(expected, rank);
    }

    [Fact]
    public async Task Setlevel_keeps_learned_rows_from_another_profession()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKKeep", level: 60, classId: SpellsingerClass);

        me.Player.LearnedSkills[BodyToMind] = 1;
        kit.World.RefreshKnownSkills(me.Player);
        Assert.True(me.Player.KnownSkills.ContainsKey(BodyToMind));

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 70"));

        Assert.True(me.Player.LearnedSkills.ContainsKey(BodyToMind),
            "setlevel must not strip another profession's row — only //setclass prunes");
        Assert.True(me.Player.KnownSkills.ContainsKey(BodyToMind));
    }

    [Fact]
    public async Task Setlevel_does_not_raise_saved_learned_skill_on_level_up()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKNoRaise", level: 1, classId: HumanClasses.Fighter);

        me.Player.LearnedSkills[PowerStrike] = 1;
        kit.World.RefreshKnownSkills(me.Player);
        Assert.Equal(1, me.Player.KnownSkills[PowerStrike]);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 40"));

        Assert.Equal(1, me.Player.LearnedSkills[PowerStrike]);
        Assert.Equal(1, me.Player.KnownSkills[PowerStrike]);
    }

    [Fact]
    public async Task Setlevel_delevel_within_nine_level_margin_keeps_skills()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKMargin", level: 40, classId: 18);

        me.Player.LearnedSkills[141] = 3;
        kit.World.RefreshKnownSkills(me.Player);
        Assert.Equal(3, me.Player.LearnedSkills[141]);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 35"));

        Assert.Equal(35, me.Player.Level);
        Assert.Equal(3, me.Player.LearnedSkills[141]);
        Assert.Equal(3, me.Player.KnownSkills[141]);
    }

    [Fact]
    public async Task Setlevel_delevel_lowers_expertise_even_if_it_was_saved()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKExpertise", level: 76, classId: HumanClasses.Fighter);

        me.Player.LearnedSkills[Expertise.SkillId] = Expertise.ForLevel(76);
        kit.World.RefreshKnownSkills(me.Player);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 40"));

        Assert.Equal(Expertise.ForLevel(40), me.Player.KnownSkills[Expertise.SkillId]);
    }

    [Fact]
    public async Task Setlevel_fans_out_skill_list_on_level_up_and_delevel()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKSkillList", level: 70, classId: 18);

        me.Player.LearnedSkills[141] = 3;
        kit.World.RefreshKnownSkills(me.Player);

        kit.Rec.Calls.Clear();
        Assert.Null(await me.BypassAsync(0, "admin_setlevel 40"));
        AssertLastSkillListMatchesPlayer(kit, me);

        kit.Rec.Calls.Clear();
        Assert.Null(await me.BypassAsync(0, "admin_setlevel 1"));
        AssertLastSkillListMatchesPlayer(kit, me);
    }

    [Fact]
    public async Task Setlevel_delevel_trims_learned_rows_outside_level_plus_nine()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKDelevel", level: 70, classId: 18);

        // Skill 1405 rows sit at getLevel 61/76: at level 1 nothing is in range.
        const int highLevelOnly = 1405;
        me.Player.LearnedSkills[highLevelOnly] = 1;
        kit.World.RefreshKnownSkills(me.Player);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 1"));

        Assert.Equal(1, me.Player.Level);
        Assert.False(me.Player.LearnedSkills.ContainsKey(highLevelOnly));
        Assert.DoesNotContain(me.SavedRecord().LearnedSkills!, s => s.SkillId == highLevelOnly);
    }

    [Fact]
    public async Task Setlevel_delevel_adjustments_persist_across_relog()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKRelog", level: 70, classId: 18);

        me.Player.LearnedSkills[141] = 3;
        kit.World.RefreshKnownSkills(me.Player);

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 1"));
        Assert.Equal(2, me.Player.LearnedSkills[141]);

        await kit.World.LeaveAsync(me.Session, CancellationToken.None);
        var relog = ZoneHandoffTestKit.NewRelogSession(me, kit.Now());
        Assert.True(await kit.World.TryEnterAsync(relog, CancellationToken.None), relog.EnterRefusal);
        Assert.True(kit.World.TryGetLivePlayer(relog, out var player));

        Assert.Equal(2, player.LearnedSkills[141]);
        Assert.Equal(2, kit.Store.FindById(me.Ticket.Account, me.Ticket.CharacterId)!.LearnedSkills!
            .Single(s => s.SkillId == 141).Level);
    }

    [Fact]
    public async Task Setclass_drops_the_previous_profession_book()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin);
        BenchPlayer me = await kit.EnterAsync(account: "KuK", name: "KuKClass", level: 40, classId: SpellsingerClass);
        me.Player.LearnedSkills[BodyToMind] = 1;
        kit.World.RefreshKnownSkills(me.Player);
        Assert.True(me.Player.KnownSkills.ContainsKey(BodyToMind));

        Assert.Null(await me.BypassAsync(0, $"admin_setclass {KnightClass}"));

        Assert.False(me.Player.LearnedSkills.ContainsKey(BodyToMind),
            "Knight must not keep the spellcaster rows after //setclass");
        Assert.False(me.Player.KnownSkills.ContainsKey(BodyToMind));
        Assert.DoesNotContain(me.SavedRecord().LearnedSkills!, s => s.SkillId == BodyToMind);
    }
}