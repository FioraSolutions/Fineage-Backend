namespace Fineage.Zone.Spawns;

/// <summary>Mobius/aCis spawn XML territory polygon (nodes + vertical slab).</summary>
public sealed record SpawnTerritoryDefinition(
    IReadOnlyList<(int X, int Y)> Nodes,
    int MinZ,
    int MaxZ,
    IReadOnlyList<IReadOnlyList<(int X, int Y)>>? Banned = null)
{
    public void ValidateOrThrow(string context)
    {
        if (Nodes is not { Count: >= 3 })
            throw new InvalidDataException($"{context} spawn territory needs at least three nodes.");
        if (MaxZ < MinZ)
            throw new InvalidDataException($"{context} spawn territory maxZ {MaxZ} is below minZ {MinZ}.");
    }
}