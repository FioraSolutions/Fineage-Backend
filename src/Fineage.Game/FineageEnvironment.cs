namespace Fineage.Game;

/// <summary>Boot-time deployment class for security gates (admin allowlist, load-test modes).</summary>
public enum FineageDeployment
{
    Development,
    Production
}

/// <summary>
/// Authoritative deployment resolution: only <c>FINEAGE_ENV</c> is read. No fallback to host framework
/// environment variables and no implicit development default.
/// </summary>
public static class FineageEnvironment
{
    public const string Variable = "FINEAGE_ENV";

    public static FineageDeployment Resolve()
    {
        string? text = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"{Variable} is required; set production or development (no fallback to DOTNET_ENVIRONMENT or ASPNETCORE_ENVIRONMENT)");
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "prod":
            case "production":
            case "live":
                return FineageDeployment.Production;
            case "dev":
            case "development":
            case "local":
            case "test":
            case "testing":
                return FineageDeployment.Development;
            default:
                throw new InvalidOperationException(
                    $"unknown {Variable} value '{text}'; use production or development");
        }
    }

    /// <summary>Refuses load-test env configuration on a production deployment.</summary>
    public static void RefuseProductionLoadTest(params (string Name, bool Active)[] probes)
    {
        if (Resolve() != FineageDeployment.Production)
            return;

        foreach (var (name, active) in probes)
        {
            if (active)
            {
                throw new InvalidOperationException(
                    $"{name} is not allowed when {Variable} is production");
            }
        }
    }
}