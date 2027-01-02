namespace Fineage.Zone.Geo;

public sealed partial class GeoEngine
{
    const int MaxLayersPerCell = 16;

    public int LayerCountAt(int worldX, int worldY)
    {
        var r = RegionAtGeo(GeoX(worldX), GeoY(worldY), out int lx, out int ly);
        if (r == null)
            return 1;
        Span<GeoCellLayer> buf = stackalloc GeoCellLayer[MaxLayersPerCell];
        return r.FillLayers(lx, ly, buf, GeoX(worldX), GeoY(worldY));
    }

    public bool TryGetLayerAt(int worldX, int worldY, int layerIndex, out GeoCellLayer layer)
    {
        int gx = GeoX(worldX), gy = GeoY(worldY);
        var r = RegionAtGeo(gx, gy, out int lx, out int ly);
        if (r == null)
        {
            layer = GeoCellLayer.Open(gx, gy);
            return layerIndex == 0;
        }

        Span<GeoCellLayer> buf = stackalloc GeoCellLayer[MaxLayersPerCell];
        int count = r.FillLayers(lx, ly, buf, gx, gy);
        if (layerIndex < 0 || layerIndex >= count)
        {
            layer = default;
            return false;
        }

        layer = buf[layerIndex];
        return true;
    }

    public int ResolveLayerIndex(int worldX, int worldY, int worldZ)
    {
        int gx = GeoX(worldX), gy = GeoY(worldY);
        var r = RegionAtGeo(gx, gy, out int lx, out int ly);
        if (r == null)
            return 0;

        Span<GeoCellLayer> buf = stackalloc GeoCellLayer[MaxLayersPerCell];
        int count = r.FillLayers(lx, ly, buf, gx, gy);
        int best = 0;
        int bestD = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            int d = Math.Abs(buf[i].WorldZ - worldZ);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }

        return best;
    }

    public static byte ComputeStepNswe(int fromGx, int fromGy, int toGx, int toGy) =>
        ComputeNswe(fromGx, fromGy, toGx, toGy);

    /// <summary>Mobius corner-cutting guard for an outgoing step (shared with <see cref="MoveCheck"/>).</summary>
    public bool PassesCornerCut(int fromGx, int fromGy, int fromZ, int toGx, int toGy) =>
        AntiCornerCut(fromGx, fromGy, fromZ, ComputeNswe(fromGx, fromGy, toGx, toGy));

    public byte NsweAt(int worldX, int worldY, int worldZ) => CellNsweAt(GeoX(worldX), GeoY(worldY), worldZ);
}