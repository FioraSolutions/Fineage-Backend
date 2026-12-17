using System.Runtime.CompilerServices;
using Fineage.Accounts;

namespace Fineage.Zone.Tests;

static class HandoffTestEnvironment
{
    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        Environment.SetEnvironmentVariable(ZoneIdentity.Variable, Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-test");
    }
}