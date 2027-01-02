using Fineage.Zone.Geo;

namespace Fineage.Zone.Spawns;

/// <summary>Point-in-polygon placement for aCis-style territory spawns (import + live respawn).</summary>
public static class SpawnTerritoryPlacement
{
    const int MaxSampleAttempts = 400;

    public static bool Contains(SpawnTerritoryDefinition territory, int x, int y) =>
        PointInRing(x, y, territory.Nodes) && !InAnyBanned(x, y, territory.Banned);

    /// <summary>
    /// Mobius/aCis territory rows ship an anchor <c>x/y/z</c> inside the polygon. Prefer it when geodata is present:
    /// aCis uses <see cref="GeoEngine.GetHeight"/> at <see cref="SpawnTerritoryDefinition.SampleHeightZ"/>.
    /// </summary>
    public static bool TryAcceptAuthoredPoint(
        SpawnTerritoryDefinition territory,
        int authoredX,
        int authoredY,
        int authoredZ,
        GeoEngine geo,
        out int x,
        out int y,
        out int z)
    {
        ArgumentNullException.ThrowIfNull(territory);
        ArgumentNullException.ThrowIfNull(geo);
        if (!Contains(territory, authoredX, authoredY))
        {
            x = y = z = 0;
            return false;
        }

        if (geo.HasGeo(authoredX, authoredY))
        {
            x = authoredX;
            y = authoredY;
            z = geo.GetHeight(authoredX, authoredY, territory.SampleHeightZ);
            return true;
        }

        if (authoredZ < territory.MinZ || authoredZ > territory.MaxZ)
        {
            x = y = z = 0;
            return false;
        }

        x = authoredX;
        y = authoredY;
        z = authoredZ;
        return true;
    }

    public static bool TrySample(
        SpawnTerritoryDefinition territory,
        Random rng,
        GeoEngine geo,
        out int x,
        out int y,
        out int z)
    {
        ArgumentNullException.ThrowIfNull(territory);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(geo);
        territory.ValidateOrThrow("territory sample");

        int minX = territory.Nodes.Min(n => n.X);
        int maxX = territory.Nodes.Max(n => n.X);
        int minY = territory.Nodes.Min(n => n.Y);
        int maxY = territory.Nodes.Max(n => n.Y);
        if (minX >= maxX || minY >= maxY)
            throw new InvalidDataException("territory sample bbox is empty.");

        for (int attempt = 0; attempt < MaxSampleAttempts; attempt++)
        {
            int px = rng.Next(minX, maxX + 1);
            int py = rng.Next(minY, maxY + 1);
            if (!Contains(territory, px, py))
                continue;
            int pz = territory.MinZ;
            if (geo.HasGeo(px, py))
            {
                // aCis Interlude: GeoData.getHeight(x, y, minZ + (maxZ - minZ) / 2), not L2Spawn ResolveSpawnZ(minZ).
                pz = geo.GetHeight(px, py, territory.SampleHeightZ);
                if (pz < territory.MinZ || pz > territory.MaxZ)
                    continue;
                if (!geo.CellAt(GeoEngine.GeoX(px), GeoEngine.GeoY(py), pz, out _, out byte nswe))
                    continue;
                if (nswe != GeoEngine.All)
                    continue;
            }

            x = px;
            y = py;
            z = pz;
            return true;
        }

        x = y = z = 0;
        return false;
    }

    static bool InAnyBanned(int x, int y, IReadOnlyList<IReadOnlyList<(int X, int Y)>>? banned)
    {
        if (banned is not { Count: > 0 })
            return false;
        foreach (var ring in banned)
        {
            if (ring is { Count: >= 3 } && PointInRing(x, y, ring))
                return true;
        }

        return false;
    }

    /// <summary>Ray-cast point-in-polygon (same rule as <c>import_region_spawns.point_in_poly</c>).</summary>
    public static bool PointInRing(int x, int y, IReadOnlyList<(int X, int Y)> ring)
    {
        bool inside = false;
        int j = ring.Count - 1;
        for (int i = 0; i < ring.Count; i++)
        {
            var (xi, yi) = ring[i];
            var (xj, yj) = ring[j];
            if ((yi > y) != (yj > y))
            {
                int denom = yj - yi;
                if (denom != 0)
                {
                    double cross = (xj - xi) * (y - yi) / (double)denom + xi;
                    if (x < cross)
                        inside = !inside;
                }
            }

            j = i;
        }

        return inside;
    }
}