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
    [InlineData(32)]
    [InlineData(36)]
    [InlineData(47)]
    [InlineData(1000)]
    [InlineData(1003)]
    [InlineData(1031)]
    [InlineData(2)]
    [InlineData(12)]
    public void TryGet_does_not_map_special_skill_or_unrelated_ids(int id)
    {
        Assert.False(SummonActionTable.TryGet(id, out _));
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