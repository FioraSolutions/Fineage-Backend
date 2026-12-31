namespace Fineage.QaBots.Supervisor;

public sealed class QaSupervisorHttpSettings
{
    public const int DefaultMaxResponseBytes = 256 * 1024;
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    public required Uri Endpoint { get; init; }
    public required string BearerToken { get; init; }
    public int MaxResponseBytes { get; init; } = DefaultMaxResponseBytes;
    public TimeSpan RequestTimeout { get; init; } = DefaultRequestTimeout;

    public static QaSupervisorHttpSettings LoadValidatedFromEnvironment()
    {
        Uri endpoint = QaSupervisorHttpUrlPolicy.ParseAndValidateEndpoint(
            Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT"));
        string token = QaSupervisorBearerToken.ValidateAndNormalize(
            Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN"));

        return new QaSupervisorHttpSettings
        {
            Endpoint = endpoint,
            BearerToken = token
        };
    }

}