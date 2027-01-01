using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Village-master class transfer prunes foreign profession tree rows (aCis setClassId / FIN-1057).</summary>
public sealed class ClassChangeSkillPruneTests
{
    const int BodyToMind = 1157;
    const int PowerStrike = 3;
    const int Fishing = 1312;
    static readonly int[] GladiatorMarks = [2627, 2734, 2762];

    [Fact]
    public async Task Same_line_second_class_does_not_prune_own_chain_skills()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, warrior) = await kit.EnterAsync(classId: 1);
        warrior.Level = 40;
        warrior.LearnedSkills[PowerStrike] = 1;
        kit.World.RefreshKnownSkills(warrior);
        Assert.True(warrior.KnownSkills.ContainsKey(PowerStrike));
        foreach (int mark in GladiatorMarks)
            warrior.Inventory!.Add(mark, 1);

        Assert.Null(kit.World.VillageMaster(session, 30109, "ElfHumanFighterChange2", "2"));

        Assert.Equal(2, warrior.ClassId);
        Assert.Equal(1, warrior.LearnedSkills[PowerStrike]);
        Assert.True(warrior.KnownSkills.ContainsKey(PowerStrike));
    }

    [Fact]
    public async Task Cross_profession_transfer_drops_foreign_tree_keeps_fishing_and_own_chain()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = kit.Record();
        var (session, warrior) = await kit.EnterAsync(classId: 1);
        warrior.Level = 40;
        warrior.LearnedSkills[BodyToMind] = 1;
        warrior.LearnedSkills[PowerStrike] = 1;
        warrior.LearnedSkills[Fishing] = 1;
        kit.World.RefreshKnownSkills(warrior);
        Assert.True(warrior.KnownSkills.ContainsKey(BodyToMind));
        foreach (int mark in GladiatorMarks)
            warrior.Inventory!.Add(mark, 1);

        Assert.Null(kit.World.VillageMaster(session, 30109, "ElfHumanFighterChange2", "2"));
        Assert.Contains("Congratulations", Assert.IsType<NpcHtmlMsg>(rec.LastHtml()).Html);

        Assert.Equal(2, warrior.ClassId);
        Assert.False(warrior.LearnedSkills.ContainsKey(BodyToMind));
        Assert.False(warrior.KnownSkills.ContainsKey(BodyToMind));
        Assert.Equal(1, warrior.LearnedSkills[PowerStrike]);
        Assert.Equal(1, warrior.LearnedSkills[Fishing]);
        Assert.DoesNotContain(
            kit.Store.FindById(session.Account, session.ObjectId)!.LearnedSkills!,
            s => s.SkillId == BodyToMind);
    }
}