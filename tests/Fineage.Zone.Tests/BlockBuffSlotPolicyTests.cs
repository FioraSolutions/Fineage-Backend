using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class BlockBuffSlotPolicyTests
{
    [Theory]
    [InlineData("PD_UP", "PD_UP", "pd_up", true)]
    [InlineData("SPEED_UP", "SPEED_UP", "speed_up", true)]
    [InlineData("IMPROVE_PA_PD_UP", "PA_PD_UP", "pa_pd_up", true)]
    [InlineData("PD_UP", "SONG_OF_EARTH", "song_of_earth", false)]
    [InlineData("PD_UP", "", "pd_up", true)]
    [InlineData("PD_UP", "PD_UP", "", true)]
    public void Token_blocks_mobius_slot_and_acis_stack(string blocked, string mobius, string stack, bool expect)
    {
        Assert.Equal(expect, BlockBuffSlotPolicy.TokenBlocksIncoming(blocked, mobius, stack));
    }

    [Fact]
    public void Normalize_slot_key_unifies_separators_and_case()
    {
        Assert.Equal("PD_UP", BlockBuffSlotPolicy.NormalizeSlotKey(" pd-up "));
        Assert.Equal("SPEED_UP", BlockBuffSlotPolicy.NormalizeSlotKey("speed_up"));
    }
}