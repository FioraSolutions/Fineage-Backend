using Fineage.Net.Contract;
using Fineage.Zone.Net;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EntityIdMapTests
{
    [Fact]
    public void AllocateOrGet_maps_object_id_to_entity_value_used_on_wire()
    {
        var map = new EntityIdMap();
        EntityId first = map.AllocateOrGet(0x00BEEF);
        EntityId second = map.AllocateOrGet(0x00BEEF);

        Assert.Equal(first, second);
        Assert.Equal((ulong)0x00BEEFu, first.Value);
        Assert.Equal(1u, first.Generation);
        Assert.Equal(0x00BEEF, first.ToObjectId());
    }
}