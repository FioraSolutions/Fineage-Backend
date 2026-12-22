using Fineage.Game;

namespace Fineage.Testing;

/// <summary>
/// Test-process bootstrap only (referenced from test assemblies, not production hosts).
/// Call from each test entry assembly's <c>[ModuleInitializer]</c> (see <c>TestHostModule</c> in zone/mobiusdiff tests).
/// </summary>
public static class TestHostEnvironment
{
    public static void EnsureFineageEnvForTests()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FineageEnvironment.Variable)))
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "development");
        NetTcpTlsTestBootstrap.EnsureConfigured();
    }
}