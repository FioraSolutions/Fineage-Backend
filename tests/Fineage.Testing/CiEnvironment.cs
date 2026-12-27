namespace Fineage.Testing;

/// <summary>
/// Detects CI runners so tests fail loudly when required services (e.g. PostgreSQL) are missing, while local
/// runs without those services can still skip with a clear message.
/// </summary>
public static class CiEnvironment
{
    public static bool IsCi =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);
}