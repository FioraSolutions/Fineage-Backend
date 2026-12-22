using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Fineage.Accounts;
using Fineage.Accounts.Security;

namespace Fineage.Login.Tests;

/// <summary>Explicit zone id for handoff tests (no in-code <c>zone-1</c> default).</summary>
static class HandoffTestEnvironment
{
    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        Environment.SetEnvironmentVariable(ZoneIdentity.Variable, Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-test");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable)))
        {
            Environment.SetEnvironmentVariable(
                SecurityEventConfiguration.IpKeyVariable,
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DeviceTokenConfiguration.HashKeyVariable)))
        {
            Environment.SetEnvironmentVariable(
                DeviceTokenConfiguration.HashKeyVariable,
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DeviceTokenConfiguration.TtlDaysVariable)))
            Environment.SetEnvironmentVariable(DeviceTokenConfiguration.TtlDaysVariable, "30");
    }
}