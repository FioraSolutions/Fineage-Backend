using Fineage.Accounts;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <c>//setlevel</c> / <c>//setclass</c> must leave the character with the book of the profession they are now,
/// not the union of every profession they have ever been. Mobius does this in <c>setClassId</c> →
/// <c>rewardSkills</c> + <c>checkPlayerSkills</c>; Fineage persists learned rows per character, so the rows have
/// to be pruned explicitly when the class or the level changes.
/// </summary>
[Collection("Zone admin gate")]
public sealed class AdminSetLevelSkillPruneTests : IDisposable
{
    const int BodyToMind = 1157;   // Necromancer/Sorcerer line only — never a Knight row
    const int SpellsingerClass = 27;
    const int KnightClass = 4;
    readonly string? _prevEnv;

    public AdminSetLevelSkillPruneTests()
    {
        _prevEnv = Environment.GetEnvironmentVariable(ZoneAdmin.EnvVar);
        Environment.SetEnvironmentVariable(ZoneAdmin.EnvVar, "1");
        ZoneAdmin.SetNamesForTest(["KuK"]);
    }

    public void Dispose()
    {
        ZoneAdmin.SetNamesForTest(null);
        Environment.SetEnvironmentVariable(ZoneAdmin.EnvVar, _prevEnv);
    }

    [Fact]
    public async Task Setlevel_drops_skills_that_belong_to_another_profession()
    {
        var kit = new WorldBench();
        BenchPlayer me = await kit.EnterAsync(name: "KuK", level: 70, classId: SpellsingerClass);

        // A row of a mystic profession the character does not have; both an active and a passive of that family.
        int passiveFromAnotherTree = kit.Game.SkillTrees.FindClass(13)!.Skills
            .First(e => e.SkillId != BodyToMind &&
                        kit.Game.SkillTrees.FindClass(SpellsingerClass)?.Skills.All(s => s.SkillId != e.SkillId) == true)
            .SkillId;
        me.Player.LearnedSkills[BodyToMind] = 1;
        me.Player.LearnedSkills[passiveFromAnotherTree] = 1;
        kit.World.RefreshKnownSkillsForTest(me.Player);
        Assert.True(me.Player.KnownSkills.ContainsKey(BodyToMind));

        Assert.Null(await me.BypassAsync(0, "admin_setlevel 70"));

        Assert.False(me.Player.LearnedSkills.ContainsKey(BodyToMind),
            "a skill from a tree the character does not own must be removed by setlevel");
        Assert.False(me.Player.LearnedSkills.ContainsKey(passiveFromAnotherTree),
            "passives of another profession must be removed by setlevel too");
        Assert.False(me.Player.KnownSkills.ContainsKey(BodyToMind));
        Assert.DoesNotContain(me.SavedRecord().LearnedSkills!, s => s.SkillId == BodyToMind);
    }

    [Fact]
    public async Task Setclass_drops_the_previous_profession_book()
    {
        var kit = new WorldBench();
        BenchPlayer me = await kit.EnterAsync(name: "KuK", level: 40, classId: SpellsingerClass);
        me.Player.LearnedSkills[BodyToMind] = 1;
        kit.World.RefreshKnownSkillsForTest(me.Player);
        Assert.True(me.Player.KnownSkills.ContainsKey(BodyToMind));

        Assert.Null(await me.BypassAsync(0, $"admin_setclass {KnightClass}"));

        Assert.False(me.Player.LearnedSkills.ContainsKey(BodyToMind),
            "Knight must not keep the spellcaster rows after //setclass");
        Assert.False(me.Player.KnownSkills.ContainsKey(BodyToMind));
        Assert.DoesNotContain(me.SavedRecord().LearnedSkills!, s => s.SkillId == BodyToMind);
    }
}
