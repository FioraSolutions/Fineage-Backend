namespace Fineage.QaBots.Sdk;

public abstract record QaActionResult
{
    public sealed record Ok(string Detail = "") : QaActionResult;
    public sealed record Refused(string Code, string Detail) : QaActionResult;
    public sealed record Timeout(string Detail) : QaActionResult;

    /// <summary>Scenario/catalog misconfiguration — not a server refusal.</summary>
    public sealed record ConfigurationError(string Code, string Detail) : QaActionResult;

    /// <summary>Deterministic brain ended the run intentionally (out of money, full bag, loop, death cap).</summary>
    public sealed record Stopped(string Reason, string Detail) : QaActionResult;

    public bool IsSuccess => this is Ok or Stopped;
}