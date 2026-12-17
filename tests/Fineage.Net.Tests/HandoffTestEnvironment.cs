using System.Runtime.CompilerServices;
using Fineage.Accounts;

namespace Fineage.Net.Tests;

/// <summary>Explicit zone id for handoff-related net tests.</summary>
static class HandoffTestEnvironment
{
    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        Environment.SetEnvironmentVariable(ZoneIdentity.Variable, Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-test");
    }
}