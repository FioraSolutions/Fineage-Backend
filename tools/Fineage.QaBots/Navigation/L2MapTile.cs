using Fineage.Zone.Simulation;

namespace Fineage.QaBots.Navigation;

/// <summary>Interlude overworld map tile labels (geodata file names, e.g. <c>22_22</c>).</summary>
public static class L2MapTile
{
    public static (int MapRegionX, int MapRegionY) MapRegionOf(int worldX, int worldY)
    {
        RegionId id = GridRegionPartition.MapTiles.RegionOf(instanceId: 0, worldX, worldY);
        return (id.X, id.Y);
    }

    public static string FormatLabel(int worldX, int worldY)
    {
        (int rx, int ry) = MapRegionOf(worldX, worldY);
        return $"{rx}_{ry}";
    }

    public static (int BucketX, int BucketY) SpatialBucket(int worldX, int worldY, int bucketSize)
    {
        if (bucketSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(bucketSize));
        return (FloorDiv(worldX, bucketSize), FloorDiv(worldY, bucketSize));
    }

    static int FloorDiv(int value, int divisor)
    {
        int quotient = value / divisor;
        if (value < 0 && value % divisor != 0)
            quotient--;
        return quotient;
    }
}