namespace Fineage.Zone.World;

/// <summary>
/// A knownlist forget with the wire generation captured while the entity was still observable in the world.
/// </summary>
public readonly record struct KnownlistRemoval(int ObjectId, uint WireGeneration)
{
    /// <summary>
    /// Captures each object's live <see cref="ZoneEntity.WireGeneration"/> — never the registry fallback (avoids
    /// relog races where the map already holds the next life).
    /// </summary>
    public static List<KnownlistRemoval> Capture(ZoneWorld world, IReadOnlyList<int> objectIds)
    {
        if (objectIds.Count == 0)
            return [];

        var list = new List<KnownlistRemoval>(objectIds.Count);
        foreach (int id in objectIds)
        {
            if (world.TryGetEntityById(id, out var entity) && entity.WireGeneration != 0)
                list.Add(new KnownlistRemoval(id, entity.WireGeneration));
            else
                ZoneLog.Error($"knownlist removal missing wire generation objectId={id}");
        }

        return list;
    }
}