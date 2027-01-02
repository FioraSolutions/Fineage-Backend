namespace Fineage.QaBots.Navigation;

public sealed class MacroNode
{
    public MacroNode(MacroNodeKey key, int anchorX, int anchorY, int anchorZ)
    {
        Key = key;
        AnchorX = anchorX;
        AnchorY = anchorY;
        AnchorZ = anchorZ;
    }

    public MacroNodeKey Key { get; }
    public int AnchorX { get; }
    public int AnchorY { get; }
    public int AnchorZ { get; }

    public float Distance2dTo(MacroNode other) =>
        Motors.MotorGeometry.Distance2d(AnchorX, AnchorY, other.AnchorX, other.AnchorY);
}