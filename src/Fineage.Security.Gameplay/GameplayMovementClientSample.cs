namespace Fineage.Security.Gameplay;

/// <summary>Last client-reported position sample for implied-speed checks (sim-thread only).</summary>
public struct GameplayMovementClientSample
{
    public bool HasValue;
    public long UnixMilliseconds;
    public int X;
    public int Y;
    public int Z;
}