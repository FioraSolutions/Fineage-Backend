using Fineage.Zone.Net;
using Fineage.Zone.World;

namespace Fineage.Zone.Tests;

/// <summary>
/// Every <see cref="ZoneWorld"/> built directly in a test (not through <see cref="WorldBench"/> or <see cref="NetTestKit"/>)
/// must be registered here so <see cref="DisposeTestOwnersAttribute"/> stops its fan-out and persist threads when the
/// test ends (#1222).
/// </summary>
internal static class TestZoneWorld
{
    /// <summary>Constructs a world and registers it with the assembly-level test owner for disposal at end of test.</summary>
    public static ZoneWorld Own(ZoneWorld world)
    {
        world.EntityWireGenerations ??= new EntityIdMap();
        DisposeTestOwnersAttribute.Own(new Adapter(world));
        return world;
    }

    sealed class Adapter(ZoneWorld world) : IDisposable
    {
        public void Dispose() => world.Dispose();
    }
}