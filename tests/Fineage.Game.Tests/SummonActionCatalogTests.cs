using Fineage.Game.Services;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SummonActionCatalogTests
{
    [Fact]
    public void LoadDefault_validates_every_special_action_and_no_npc_parameter_ids()
    {
        var catalog = SummonCatalog.LoadDefault();
        Assert.Equal(new[] { 41, 1000, 1039, 1040 }, catalog.Actions.NoNpcParameterActionIds);
        foreach (int id in new[] { 32, 36, 39, 41, 47, 1000, 1003, 1004, 1039, 1040 })
            Assert.NotNull(catalog.Actions.Find(id));
    }

    [Fact]
    public void Named_actions_resolve_from_npc_parameters()
    {
        var catalog = SummonCatalog.LoadDefault();
        var steal = catalog.Actions.Find(47)!;
        Assert.True(catalog.Actions.TryResolve(14528, steal, 20, out int skillId, out int level));
        Assert.Equal(4260, skillId);
        Assert.Equal(2, level);

        var buff = catalog.Actions.Find(1004)!;
        Assert.True(catalog.Actions.TryResolve(12311, buff, 20, out skillId, out level));
        Assert.Equal(4711, skillId);
        Assert.Equal(1, level);
    }

    [Fact]
    public void ValidateAgainst_rejects_undefined_skill_level_in_npc_parameters()
    {
        var summons = SummonCatalog.LoadDefault();
        var skills = SkillCatalog.Load(
            TeleportCatalog.FindFile(SkillCatalog.FileName)
            ?? throw new InvalidOperationException("skills.json missing"));
        var actionsJson = File.ReadAllText(
            TeleportCatalog.FindFile(SummonActionCatalog.FileName)
            ?? throw new InvalidOperationException("summon-actions.json missing"));
        actionsJson = actionsJson.Replace(
            """
               "Buff": [
                4711,
                1
               ]
            """,
            """
               "Buff": [
                4711,
                99
               ]
            """,
            StringComparison.Ordinal);
        var broken = SummonActionCatalog.Parse(actionsJson);
        var ex = Assert.Throws<InvalidDataException>(() => broken.ValidateAgainst(summons, skills));
        Assert.Contains("4711", ex.Message);
        Assert.Contains("99", ex.Message);
    }

    [Fact]
    public void Hardcoded_actions_resolve_from_pet_skill_data()
    {
        var catalog = SummonCatalog.LoadDefault();
        var hammer = catalog.Actions.Find(1000)!;
        Assert.True(catalog.Actions.TryResolve(14737, hammer, 70, out int skillId, out int level));
        Assert.Equal(4079, skillId);
        Assert.True(level > 0);

        var cannon = catalog.Actions.Find(1039)!;
        Assert.True(catalog.Actions.TryResolve(14839, cannon, 70, out skillId, out level));
        Assert.Equal(5110, skillId);

        var kat = catalog.Actions.Find(47)!;
        Assert.False(catalog.Actions.TryResolve(14111, kat, 20, out _, out _));
    }
}
