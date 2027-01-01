using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>Extra A* cost on geo cells (wall scrape avoidance + temporary stuck marks).</summary>
public sealed class PathCellPenalties
{
    readonly Dictionary<(int Gx, int Gy, int Layer), (float Cost, DateTimeOffset Expires)> _temporary = [];
    readonly object _gate = new();

    public void MarkExpensive(int geoX, int geoY, int layerIndex, float extraCost, TimeSpan ttl, TimeProvider time)
    {
        lock (_gate)
        {
            _temporary[(geoX, geoY, layerIndex)] = (extraCost, time.GetUtcNow() + ttl);
        }
    }

    public void MarkSegmentExpensive(
        IReadOnlyList<(int X, int Y, int Z)> segment,
        GeoEngine geo,
        float extraCost,
        TimeSpan ttl,
        TimeProvider time)
    {
        foreach (var (x, y, z) in segment)
        {
            int gx = GeoEngine.GeoX(x), gy = GeoEngine.GeoY(y);
            int layer = geo.ResolveLayerIndex(x, y, z);
            MarkExpensive(gx, gy, layer, extraCost, ttl, time);
        }
    }

    public float ExtraCost(int geoX, int geoY, int layerIndex, TimeProvider time)
    {
        lock (_gate)
        {
            if (!_temporary.TryGetValue((geoX, geoY, layerIndex), out var row))
                return 0f;
            if (time.GetUtcNow() >= row.Expires)
            {
                _temporary.Remove((geoX, geoY, layerIndex));
                return 0f;
            }

            return row.Cost;
        }
    }

    public void Clear()
    {
        lock (_gate)
            _temporary.Clear();
    }
}