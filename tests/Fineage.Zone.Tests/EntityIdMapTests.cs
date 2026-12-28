using Fineage.Net.Contract;
using Fineage.Zone.Net;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EntityIdMapTests
{
    [Fact]
    public void BeginLife_starts_at_one_and_ToEntityId_round_trips()
    {
        var map = new EntityIdMap();
        uint gen = map.BeginLife(0x00BEEF);
        EntityId wire = map.ToEntityId(0x00BEEF);

        Assert.Equal(1u, gen);
        Assert.Equal((ulong)0x00BEEFu, wire.Value);
        Assert.Equal(1u, wire.Generation);
        Assert.Equal(0x00BEEF, wire.ToObjectId());
    }

    [Fact]
    public void BeginLife_bumps_generation_for_same_object_id()
    {
        var map = new EntityIdMap();
        Assert.Equal(1u, map.BeginLife(7));
        Assert.Equal(2u, map.BeginLife(7));
        Assert.Equal(2u, map.ToEntityId(7).Generation);
    }

}