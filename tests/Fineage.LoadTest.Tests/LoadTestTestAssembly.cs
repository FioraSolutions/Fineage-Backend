using System.Runtime.CompilerServices;
using Fineage.LoadTest;
using Fineage.Testing.Postgres;

namespace Fineage.LoadTest.Tests;

internal static class LoadTestTestAssembly
{
    [ModuleInitializer]
    public static void SetRequiredLoadTestPassword()
    {
        Environment.SetEnvironmentVariable(
            LoadTestEnvironment.PasswordVariable,
            HandoffTestSecrets.LoadTestPassword);
    }
}