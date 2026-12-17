using System.Runtime.CompilerServices;
using Fineage.Accounts;
using Fineage.LoadTest;
using Fineage.Testing.Postgres;

namespace Fineage.LoadTest.Tests;

internal static class LoadTestTestAssembly
{
    [ModuleInitializer]
    public static void SetRequiredLoadTestPassword()
    {
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        Environment.SetEnvironmentVariable(
            ZoneIdentity.Variable,
            Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-loadtest");
        Environment.SetEnvironmentVariable(
            LoadTestEnvironment.PasswordVariable,
            HandoffTestSecrets.LoadTestPassword);
    }
}