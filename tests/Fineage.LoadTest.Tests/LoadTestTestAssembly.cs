using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.LoadTest;
using Fineage.Testing;
using Fineage.Testing.Postgres;

namespace Fineage.LoadTest.Tests;

internal static class LoadTestTestAssembly
{
    [ModuleInitializer]
    public static void SetRequiredLoadTestPassword()
    {
        TestHostEnvironment.EnsureFineageEnvForTests();
        Environment.SetEnvironmentVariable("FINEAGE_ENV", Environment.GetEnvironmentVariable("FINEAGE_ENV") ?? "development");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable)))
        {
            Environment.SetEnvironmentVariable(
                SecurityEventConfiguration.IpKeyVariable,
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        }
        Environment.SetEnvironmentVariable(
            DeviceTokenConfiguration.HashKeyVariable,
            Environment.GetEnvironmentVariable(DeviceTokenConfiguration.HashKeyVariable)
            ?? "M0dTZWN1cml0eUxvZ0lwS2V5Rm9yQ0lPdGhlc2VBcmU0NGJ5dGVzTG9uZw==");
        Environment.SetEnvironmentVariable(
            DeviceTokenConfiguration.TtlDaysVariable,
            Environment.GetEnvironmentVariable(DeviceTokenConfiguration.TtlDaysVariable) ?? "30");
        Environment.SetEnvironmentVariable(
            ZoneIdentity.Variable,
            Environment.GetEnvironmentVariable(ZoneIdentity.Variable) ?? "zone-loadtest");
        Environment.SetEnvironmentVariable(
            LoadTestEnvironment.PasswordVariable,
            HandoffTestSecrets.LoadTestPassword);
    }
}