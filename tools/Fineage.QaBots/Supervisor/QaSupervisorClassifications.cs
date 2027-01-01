namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorClassifications
{
    public const string ServerBug = "server_bug";
    public const string Inconclusive = "inconclusive";
    public const string BotBrainGap = "bot_brain_gap";

    public const string LikelyFlake = "likely_flake";
    public const string ClientMisconfig = "client_misconfig";

    static readonly HashSet<string> Allowed =
    [
        ServerBug,
        Inconclusive,
        BotBrainGap,
        LikelyFlake,
        ClientMisconfig
    ];

    public static string NormalizeOrThrow(string? raw)
    {
        string normalized = TryNormalize(raw);
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("supervisor HTTP response missing classification.");
        return normalized;
    }

    /// <summary>Maps empty/unknown model classifications to <see cref="Inconclusive"/> instead of failing the panel.</summary>
    public static string TryNormalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Inconclusive;

        string value = raw.Trim();
        return Allowed.Contains(value) ? value : Inconclusive;
    }
}