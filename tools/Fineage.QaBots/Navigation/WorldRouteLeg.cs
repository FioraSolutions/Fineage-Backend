namespace Fineage.QaBots.Navigation;

public abstract class WorldRouteLeg;

public sealed class WorldWalkRouteLeg(int x, int y, int z, PathGoal goal) : WorldRouteLeg
{
    public int X { get; } = x;
    public int Y { get; } = y;
    public int Z { get; } = z;
    public PathGoal Goal { get; } = goal;
}

public sealed class WorldGatekeeperRouteLeg(MacroGatekeeperEdge edge, int quotedAdenaFee) : WorldRouteLeg
{
    public MacroGatekeeperEdge Edge { get; } = edge;
    public int QuotedAdenaFee { get; } = quotedAdenaFee;
}