using System.Runtime.CompilerServices;
using Fineage.Game;

namespace Fineage.Zone.Tests;

static class ZoneTestDefaults
{
    [ModuleInitializer]
    internal static void EnsureFineageEnvForTests()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FineageEnvironment.Variable)))
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "development");
    }
}