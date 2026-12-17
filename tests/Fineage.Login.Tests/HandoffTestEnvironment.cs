using System.Runtime.CompilerServices;
using Fineage.Accounts;

namespace Fineage.Login.Tests;

/// <summary>Explicit zone id for handoff tests (no in-code <c>zone-1</c> default).</summary>
static class HandoffTestEnvironment
{
    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        Environment.SetEnvironmentVariable(ZoneIdentity.Variable, Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-test");
    }
}