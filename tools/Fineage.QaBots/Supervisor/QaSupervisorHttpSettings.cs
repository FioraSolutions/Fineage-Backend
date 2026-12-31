namespace Fineage.QaBots.Supervisor;

public sealed class QaSupervisorHttpSettings
{
    public const int DefaultMaxResponseBytes = 256 * 1024;

    public required Uri Endpoint { get; init; }
    public required string BearerToken { get; init; }
    public int MaxResponseBytes { get; init; } = DefaultMaxResponseBytes;
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public static QaSupervisorHttpSettings FromEnvironment()
    {
        Uri endpoint = QaSupervisorHttpUrlPolicy.ParseAndValidateEndpoint(
            Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT"));
        string? token = Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException(
                "FINEAGE_QA_SUPERVISOR=http requires FINEAGE_QA_SUPERVISOR_HTTP_TOKEN.");

        return new QaSupervisorHttpSettings
        {
            Endpoint = endpoint,
            BearerToken = token.Trim()
        };
    }
}