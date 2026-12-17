namespace Fineage.Testing.Postgres;

/// <summary>
/// Shared Login↔Zone handoff secret for unit tests only (≥32 UTF-8 bytes). Not used in production startup paths.
/// </summary>
public static class HandoffTestSecrets
{
    public const string Primary = "fineage-unit-test-handoff-secret-32b-minimum";

    public const string Secondary = "fineage-unit-test-handoff-secret-secondary-32b";

    /// <summary>Load-test bot password for unit tests (≥32 UTF-8 bytes).</summary>
    public const string LoadTestPassword = "fineage-unit-test-loadtest-password-32b";
}