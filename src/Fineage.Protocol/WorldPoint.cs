namespace Fineage.Protocol;

/// <summary>An x/y/z world position (L2 units) captured when a message is emitted.</summary>
public readonly record struct WorldPoint(int X, int Y, int Z);
