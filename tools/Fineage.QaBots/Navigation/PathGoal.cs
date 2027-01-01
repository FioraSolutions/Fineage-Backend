namespace Fineage.QaBots.Navigation;

/// <summary>Reach area: any position within <see cref="Radius2d"/> (and <see cref="MaxDz"/>) of the anchor counts as arrived.</summary>
public readonly record struct PathGoal(int X, int Y, int Z, int Radius2d = 24, int MaxDz = 64)
{
    public static PathGoal Point(int x, int y, int z) => new(x, y, z, Radius2d: 96, MaxDz: 128);

    public static PathGoal InteractionRange(int x, int y, int z, int range = 150) => new(x, y, z, range);

    public bool Contains(int x, int y, int z)
    {
        long dx = x - X;
        long dy = y - Y;
        return dx * dx + dy * dy <= (long)Radius2d * Radius2d && Math.Abs(z - Z) <= MaxDz;
    }
}