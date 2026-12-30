using System.Runtime.CompilerServices;
using Fineage.LoadTest;
using Fineage.Testing.Postgres;

namespace Fineage.QaBots.Tests;

internal static class QaBotsTestAssembly
{
    [ModuleInitializer]
    public static void Init()
    {
        Environment.SetEnvironmentVariable(
            LoadTestEnvironment.PasswordVariable,
            HandoffTestSecrets.LoadTestPassword);
    }
}