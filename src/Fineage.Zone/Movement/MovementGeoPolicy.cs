namespace Fineage.Zone.Movement;

/// <summary>
/// Shared geo movement policy (aCis Interlude <c>L2Character.moveToLocation</c>): when a straight leg is clipped by
/// <see cref="Geo.GeoEngine.MoveCheck"/>, async pathfinding is queued only if the clip loss exceeds
/// <see cref="PathfindMinClipLoss"/> and the clipped leg is still shorter than <see cref="PathfindMaxMoveDistance"/>.
/// Swimming uses <see cref="WaterMaxMoveLength"/> and skips geo pathfinding.
/// </summary>
public static class MovementGeoPolicy
{
    /// <summary>aCis: <c>originalDistance - distance &gt; 30</c> before <c>findPath</c> (moveToLocation).</summary>
    public const int PathfindMinClipLoss = 30;

    /// <summary>aCis: pathfinding is not attempted when the MoveCheck-clipped leg is already beyond this distance.</summary>
    public const int PathfindMaxMoveDistance = 2000;

    /// <summary>aCis: max planar click distance per leg while inside a water zone.</summary>
    public const int WaterMaxMoveLength = 700;

    public static bool ShouldQueueGeoPath(double originalDistance2D, double clippedDistance2D) =>
        clippedDistance2D < PathfindMaxMoveDistance
        && originalDistance2D - clippedDistance2D > PathfindMinClipLoss;

    /// <summary>
    /// aCis water clamp: when planar distance exceeds <paramref name="maxLength"/>, scale the destination along the
    /// straight leg (XY distance gate; Z follows the same factor).
    /// </summary>
    public static void ClampLeg2D(
        int curX, int curY, int curZ,
        ref int destX, ref int destY, ref int destZ,
        int maxLength = WaterMaxMoveLength)
    {
        double dx = destX - curX;
        double dy = destY - curY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance <= maxLength || distance < 1)
            return;

        double divider = maxLength / distance;
        double dz = destZ - curZ;
        destX = curX + (int)(divider * dx);
        destY = curY + (int)(divider * dy);
        destZ = curZ + (int)(divider * dz);
    }

    internal static double PlanarDistance(int ax, int ay, int bx, int by)
    {
        double dx = bx - ax;
        double dy = by - ay;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}