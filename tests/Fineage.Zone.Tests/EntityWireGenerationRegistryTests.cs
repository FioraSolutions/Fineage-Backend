using System.Reflection;
using Fineage.Zone.Net;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class EntityWireGenerationRegistryTests
{
    [Fact]
    public void BeginLife_wraps_from_uint_max_to_one()
    {
        var map = new EntityIdMap();
        SeedGeneration(map, objectId: 9, uint.MaxValue);
        Assert.Equal(1u, map.BeginLife(9));
        Assert.Equal(1u, map.ToEntityId(9).Generation);
    }

    static void SeedGeneration(EntityIdMap map, int objectId, uint generation)
    {
        FieldInfo? field = typeof(EntityIdMap).GetField("_generation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var dict = (Dictionary<int, uint>)field.GetValue(map)!;
        dict[objectId] = generation;
    }
}