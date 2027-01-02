namespace Fineage.QaBots.Navigation;

public readonly record struct MacroPathStep(MacroNodeKey Node, MacroGraphEdge? IncomingEdge);