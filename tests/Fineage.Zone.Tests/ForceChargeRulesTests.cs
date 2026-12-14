using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ForceChargeRulesTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 7)]
    public void MaxCharges_table_resolves_to_skill_level(int level, int expected)
    {
        var row = new SkillEffectCatalog.Effect("FocusEnergy", "", 100, 1) { Extra = new Dictionary<string, string> { ["charge"] = "#maxCharges" } };
        Assert.True(ForceChargeRules.TryResolveCap(row, 8, level, out int cap));
        Assert.Equal(expected, cap);
    }

    [Fact]
    public void Literal_charge_param_is_the_cap()
    {
        var row = new SkillEffectCatalog.Effect("FocusEnergy", "", 100, 1) { Extra = new Dictionary<string, string> { ["charge"] = "7" } };
        Assert.True(ForceChargeRules.TryResolveCap(row, 345, 1, out int cap));
        Assert.Equal(7, cap);
    }

    [Fact]
    public void Decay_interval_matches_mobius_reset_charges_task()
    {
        Assert.Equal(600_000, ForceChargeRules.DecayMs);
    }

    [Fact]
    public void Missing_charge_param_fails()
    {
        var row = new SkillEffectCatalog.Effect("FocusEnergy", "", 100, 1);
        Assert.False(ForceChargeRules.TryResolveCap(row, 8, 1, out _));
    }

    [Fact]
    public void Self_scope_focus_energy_is_found_beside_combat_rows()
    {
        // Sonic Rage (345) in data/skill-effects.json: PhysicalAttack GENERAL + FocusEnergy SELF charge=7.
        var rows = new[]
        {
            new SkillEffectCatalog.Effect("PhysicalAttack", "", 100, 1) { Scope = "GENERAL" },
            new SkillEffectCatalog.Effect("FocusEnergy", "", 100, 1)
            {
                Scope = "SELF",
                Extra = new Dictionary<string, string> { ["charge"] = "7" }
            }
        };
        Assert.True(ForceChargeRules.HasSelfFocusEnergy(rows));
        Assert.True(ForceChargeRules.TryResolveCap(rows[1], 345, 1, out int cap));
        Assert.Equal(7, cap);
    }

    [Fact]
    public void General_scope_focus_energy_is_not_a_self_charge()
    {
        // Sonic Focus (8): its <for> FocusEnergy is GENERAL on a SELF-target skill.
        var rows = new[]
        {
            new SkillEffectCatalog.Effect("FocusEnergy", "", 100, 1)
            {
                Scope = "GENERAL",
                Extra = new Dictionary<string, string> { ["charge"] = "#maxCharges" }
            }
        };
        Assert.False(ForceChargeRules.HasSelfFocusEnergy(rows));
        Assert.True(ForceChargeRules.TryFindFocusEnergy(rows, out _));
    }
}