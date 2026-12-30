using Fineage.Protocol;
using Xunit;

namespace Fineage.Protocol.Tests;

public sealed class SummonActionTableTests
{
    static readonly (int Id, SummonActionOwner Owner, SummonActionKind Kind)[] PrA =
    [
        (15, SummonActionOwner.PetOrServitor, SummonActionKind.ToggleFollow),
        (16, SummonActionOwner.PetOrServitor, SummonActionKind.Attack),
        (17, SummonActionOwner.PetOrServitor, SummonActionKind.Stop),
        (18, SummonActionOwner.PetOrServitor, SummonActionKind.PickUp),
        (19, SummonActionOwner.PetOrServitor, SummonActionKind.UnsummonPet),
        (21, SummonActionOwner.ServitorOnly, SummonActionKind.ToggleFollow),
        (22, SummonActionOwner.ServitorOnly, SummonActionKind.Attack),
        (23, SummonActionOwner.ServitorOnly, SummonActionKind.Stop),
        (52, SummonActionOwner.ServitorOnly, SummonActionKind.UnsummonServitor),
        (53, SummonActionOwner.ServitorOnly, SummonActionKind.MoveTo),
        (54, SummonActionOwner.PetOrServitor, SummonActionKind.MoveTo),
        (1001, SummonActionOwner.PetOrServitor, SummonActionKind.SinEaterChat),
    ];

    static readonly (int Id, SummonActionOwner Owner, SummonActionKind Kind, string? Name, int SkillId, SummonSkillTarget Target)[] Specials =
    [
        (32, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (36, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "RangeDebuff", 0, SummonSkillTarget.Current),
        (39, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "RangeDD", 0, SummonSkillTarget.Current),
        (41, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 4230, SummonSkillTarget.DoorOrFlag),
        (42, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "HealMagic", 0, SummonSkillTarget.Current),
        (43, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (44, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (45, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "HealMagic", 0, SummonSkillTarget.Owner),
        (46, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (47, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (48, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (1000, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 4079, SummonSkillTarget.DoorOrFlag),
        (1003, SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "PhysicalSpecial", 0, SummonSkillTarget.Current),
        (1004, SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "Buff", 0, SummonSkillTarget.Owner),
        (1005, SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (1006, SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "Heal", 0, SummonSkillTarget.Owner),
        (1007, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff1", 0, SummonSkillTarget.Owner),
        (1008, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff2", 0, SummonSkillTarget.Owner),
        (1009, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (1010, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff1", 0, SummonSkillTarget.Owner),
        (1011, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff2", 0, SummonSkillTarget.Owner),
        (1012, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        (1013, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DeBuff1", 0, SummonSkillTarget.Current),
        (1014, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DeBuff2", 0, SummonSkillTarget.Current),
        (1015, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Heal", 0, SummonSkillTarget.Current),
        (1016, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        (1017, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        (1031, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        (1032, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        (1033, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial3", 0, SummonSkillTarget.Current),
        (1034, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        (1035, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        (1036, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        (1037, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        (1038, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial3", 0, SummonSkillTarget.Current),
        (1039, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 5110, SummonSkillTarget.Current),
        (1040, SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 5111, SummonSkillTarget.Current),
    ];

    [Theory]
    [MemberData(nameof(PrAIds))]
    public void TryGet_maps_pr_a_action_ids(int id, SummonActionOwner owner, SummonActionKind kind)
    {
        Assert.True(SummonActionTable.TryGet(id, out var entry));
        Assert.Equal(owner, entry.Owner);
        Assert.Equal(kind, entry.Kind);
    }

    public static IEnumerable<object[]> PrAIds() =>
        PrA.Select(row => new object[] { row.Id, row.Owner, row.Kind });

    [Theory]
    [MemberData(nameof(SpecialIds))]
    public void TryGet_maps_special_action_ids(
        int id, SummonActionOwner owner, SummonActionKind kind, string? name, int skillId, SummonSkillTarget target)
    {
        Assert.True(SummonActionTable.TryGet(id, out var entry));
        Assert.Equal(owner, entry.Owner);
        Assert.Equal(kind, entry.Kind);
        Assert.Equal(name, entry.SkillName);
        Assert.Equal(skillId, entry.SkillId);
        Assert.Equal(target, entry.Target);
    }

    public static IEnumerable<object[]> SpecialIds() =>
        Specials.Select(row => new object[] { row.Id, row.Owner, row.Kind, row.Name!, row.SkillId, row.Target });

    [Theory]
    [InlineData(2)]
    [InlineData(12)]
    public void TryGet_does_not_map_unrelated_ids(int id)
    {
        Assert.False(SummonActionTable.TryGet(id, out _));
    }

    [Fact]
    public void NoNpcParameterActionIds_are_the_hardcoded_or_mode_actions()
    {
        Assert.Equal(new[] { 41, 1000, 1039, 1040 }, SummonActionTable.NoNpcParameterActionIds);
        foreach (int id in SummonActionTable.NoNpcParameterActionIds)
        {
            Assert.True(SummonActionTable.TryGet(id, out var entry));
            Assert.True(string.IsNullOrEmpty(entry.SkillName));
        }
    }

    [Theory]
    [InlineData(12564)]
    [InlineData(12621)]
    [InlineData(14702)]
    [InlineData(14736)]
    [InlineData(14111)]
    public void IsPassiveSummonNpc_flags_passive_templates(int npcId)
    {
        Assert.Equal(npcId is 12564 or 12621 or (>= 14702 and <= 14736),
            SummonActionTable.IsPassiveSummonNpc(npcId));
    }
}
