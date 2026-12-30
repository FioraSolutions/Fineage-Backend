using Fineage.Zone.Net;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// The single zone-scoped generation registry; <see cref="Fineage.Zone.Net.NetZoneServer"/> shares this map.
    /// </summary>
    public IEntityWireGeneration EntityWireGenerations { get; } = new EntityIdMap();

    internal uint BeginEntityWireLife(int objectId) =>
        EntityWireGenerations?.BeginLife(objectId)
        ?? throw new InvalidOperationException(
            $"{nameof(EntityWireGenerations)} is not configured on {nameof(ZoneWorld)}.");

    internal void AssignEntityWireLife(ZoneEntity entity) =>
        entity.WireGeneration = BeginEntityWireLife(entity.ObjectId);

    internal bool TryGetEntityWireGeneration(int objectId, out uint generation)
    {
        if (EntityWireGenerations == null)
        {
            generation = 0;
            return false;
        }

        return EntityWireGenerations.TryGetGeneration(objectId, out generation);
    }

    internal static uint RequireWireGeneration(ZoneEntity entity)
    {
        if (entity.WireGeneration == 0)
            throw new InvalidOperationException(
                $"objectId={entity.ObjectId} has WireGeneration=0; BeginLife was not called for this life.");
        return entity.WireGeneration;
    }

    internal void BindPlayerWireGenerationFromRegistry(ZoneEntity entity)
    {
        if (entity.WireGeneration != 0)
            return;
        if (!TryGetEntityWireGeneration(entity.ObjectId, out uint gen))
            throw new InvalidOperationException(
                $"player objectId={entity.ObjectId} entered world without a wire generation (zone auth BeginLife missing).");
        entity.WireGeneration = gen;
    }
}