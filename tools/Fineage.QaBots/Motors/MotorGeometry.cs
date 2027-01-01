namespace Fineage.QaBots.Motors;

internal static class MotorGeometry
{
    public const int ArrivalRadiusXy = 24;
    public const int ArrivalMaxDz = 64;
    public const int GeodataCellUnits = 16;
    public const int MaxMoveSegment2d = 1800;
    public const int PositionCorrectionDetourOffset = 600;
    public const float DefaultMoveSpeed = 120f;
    public const float MinMoveSpeed = 50f;

    public static int Distance2d(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    public static bool IsArrived(int x, int y, int z, int destX, int destY, int destZ) =>
        Distance2d(x, y, destX, destY) <= ArrivalRadiusXy && Math.Abs(z - destZ) <= ArrivalMaxDz;

    public static (int X, int Y) StepToward(int fromX, int fromY, int toX, int toY, int maxStep2d)
    {
        int dist = Distance2d(fromX, fromY, toX, toY);
        if (dist <= maxStep2d)
            return (toX, toY);
        double scale = maxStep2d / (double)dist;
        return (
            fromX + (int)Math.Round((toX - fromX) * scale),
            fromY + (int)Math.Round((toY - fromY) * scale));
    }

    public static (int X, int Y) PerpendicularOffset(int fromX, int fromY, int toX, int toY, int offset, bool flipSide = false)
    {
        int dx = toX - fromX;
        int dy = toY - fromY;
        int dist = Math.Max(1, Distance2d(0, 0, dx, dy));
        int sign = flipSide ? -1 : 1;
        int ox = (-dy * offset * sign) / dist;
        int oy = (dx * offset * sign) / dist;
        return (fromX + ox, fromY + oy);
    }

    public static double ComputeMoveTimeoutSeconds(int distance2d, float moveSpeed)
    {
        float speed = Math.Max(moveSpeed, MinMoveSpeed);
        double seconds = distance2d / speed * 1.5 + 2.0;
        return Math.Clamp(seconds, 4.0, 45.0);
    }
}