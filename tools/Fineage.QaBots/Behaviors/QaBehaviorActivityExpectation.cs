namespace Fineage.QaBots.Behaviors;

/// <summary>
/// Whether a behavior should contribute to displacement-based stall detection.
/// </summary>
public enum QaBehaviorActivityExpectation
{
    /// <summary>Fight, move, grind, travel — stall if no displacement/progress.</summary>
    ExpectsActivity,

    /// <summary>Rest, shop, asserts, party/clan wait — no displacement stall while active.</summary>
    Passive,
}