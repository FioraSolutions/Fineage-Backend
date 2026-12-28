using Fineage.Net.Contract;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

static class EntityWireRefs
{
    public static EntityId FromEntity(ZoneEntity entity) =>
        EntityId.FromObjectId(entity.ObjectId, ZoneWorld.RequireWireGeneration(entity));

    public static EntityId FromObject(int objectId, uint generation) =>
        generation == 0
            ? throw new InvalidOperationException($"objectId={objectId} wire generation is 0")
            : EntityId.FromObjectId(objectId, generation);
}