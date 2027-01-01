namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorClassifications
{
    public const string ServerBug = "server_bug";
    public const string Inconclusive = "inconclusive";
    public const string BotBrainGap = "bot_brain_gap";

    static readonly HashSet<string> Allowed =
    [
        ServerBug,
        Inconclusive,
        BotBrainGap
    ];

    public static string NormalizeOrThrow(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("supervisor HTTP response missing classification.");

        string value = raw.Trim();
        if (!Allowed.Contains(value))
            throw new InvalidOperationException("supervisor HTTP response has unknown classification.");

        return value;
    }
}