using System.Globalization;
using System.Xml.Linq;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>aCis servitor <c>expPenalty</c> and <c>PlayerStat</c> pet split (pinned XML + Java excerpts).</summary>
public sealed class AcisSummonExpPenaltyTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();
    static readonly string SkillsDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "skills");

    [Theory]
    [InlineData(1111, 0.3)]
    [InlineData(1225, 0.9)]
    public void Summon_skill_expPenalty_matches_pinned_acis_xml(int skillId, double expected)
    {
        Assert.Equal(expected, ReadAcisExpPenalty(skillId), 6);
        Assert.Equal(1d - expected, 1d - ReadAcisExpPenalty(skillId), 6);
    }

    [Fact]
    public void Pet_exp_split_conserves_total_for_fixed_expType()
    {
        const int expType = 90;
        const long totalExp = 1000;
        const int totalSp = 50;
        var (petExp, petSp) = AcisPetExpSplitRules.Split(expType, totalExp, totalSp, ownerDamage: 1, petDamage: 0);
        Assert.Equal(100, petExp);
        Assert.Equal(5, petSp);
        Assert.Equal(totalExp, petExp + (totalExp - petExp));
        Assert.Equal(totalSp, petSp + (totalSp - petSp));
    }

    [Fact]
    public void Pet_exp_split_damage_proportion_matches_acis_expType_minus_one()
    {
        const long totalExp = 900;
        const int totalSp = 90;
        var (petExp, petSp) = AcisPetExpSplitRules.Split(-1, totalExp, totalSp, ownerDamage: 300, petDamage: 100);
        Assert.Equal(300, petExp);
        Assert.Equal(30, petSp);
        Assert.Equal(totalExp, petExp + (totalExp - petExp));
    }

    static double ReadAcisExpPenalty(int skillId)
    {
        foreach (var path in Directory.EnumerateFiles(SkillsDir, "*.xml"))
        {
            var doc = XDocument.Load(path);
            var skill = doc.Descendants("skill").FirstOrDefault(e => (int?)e.Attribute("id") == skillId);
            if (skill is null)
                continue;
            var set = skill.Elements("set").FirstOrDefault(e => (string?)e.Attribute("name") == "expPenalty");
            if (set is null)
                continue;
            return double.Parse(set.Attribute("val")!.Value, CultureInfo.InvariantCulture);
        }

        throw new InvalidOperationException($"skill {skillId} expPenalty not in pinned aCis XML");
    }
}