namespace Fineage.QaBots.Sdk;

public abstract record QaActionResult
{
    public sealed record Ok(string Detail = "") : QaActionResult;
    public sealed record Refused(string Code, string Detail) : QaActionResult;
    public sealed record Timeout(string Detail) : QaActionResult;

    public bool IsSuccess => this is Ok;
}