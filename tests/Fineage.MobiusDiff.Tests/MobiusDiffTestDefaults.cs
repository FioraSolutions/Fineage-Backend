using System.Runtime.CompilerServices;
using Fineage.Game;

namespace Fineage.MobiusDiff.Tests;

static class MobiusDiffTestDefaults
{
    [ModuleInitializer]
    internal static void EnsureFineageEnvForTests()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FineageEnvironment.Variable)))
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "development");
    }
}