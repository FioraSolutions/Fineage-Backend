using Fineage.Net.Contract;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Bridge ZoneWorld int object ids ↔ Net EntityId (not a gameplay adapter). Thread-safe: world fan-out sends run after
/// the step, alongside handlers that allocate on I/O threads.
/// </summary>
public sealed class EntityIdMap : IEntityWireGeneration
{
    readonly Dictionary<int, uint> _generation = new();

    /// <inheritdoc />
    public uint BeginLife(int objectId)
    {
        lock (_generation)
        {
            if (!_generation.TryGetValue(objectId, out uint gen))
                gen = 1;
            else
                gen = gen == uint.MaxValue ? 1u : gen + 1;
            _generation[objectId] = gen;
            return gen;
        }
    }

    /// <inheritdoc />
    public bool TryGetGeneration(int objectId, out uint generation)
    {
        lock (_generation)
            return _generation.TryGetValue(objectId, out generation);
    }

    public EntityId ToEntityId(int objectId)
    {
        if (!TryGetGeneration(objectId, out uint generation))
        {
            ZoneLog.Error($"EntityIdMap: encode/read for unknown objectId={objectId} with no BeginLife");
            return EntityId.FromObjectId(objectId, 0);
        }

        return EntityId.FromObjectId(objectId, generation);
    }
}