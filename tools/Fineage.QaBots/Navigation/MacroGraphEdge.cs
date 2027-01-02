namespace Fineage.QaBots.Navigation;

public sealed class MacroGraphEdge
{
    public MacroGraphEdge(MacroNodeKey to, MacroEdgeKind kind, float walkCost, MacroGatekeeperEdge? gatekeeper)
    {
        To = to;
        Kind = kind;
        WalkCost = walkCost;
        Gatekeeper = gatekeeper;
    }

    public MacroNodeKey To { get; }
    public MacroEdgeKind Kind { get; }
    public float WalkCost { get; }
    public MacroGatekeeperEdge? Gatekeeper { get; }

    public int AdenaFee => Gatekeeper?.QuotedAdenaFee ?? 0;
}