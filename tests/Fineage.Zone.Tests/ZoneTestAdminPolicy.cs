using Fineage.Game;
using Fineage.Zone;
using Fineage.Zone.Security;

namespace Fineage.Zone.Tests;

/// <summary>Explicit admin policies for zone tests (fixture path, no production defaults).</summary>
internal static class ZoneTestAdminPolicy
{
    internal static readonly string FixtureDataDir =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "zone-admin");

    internal static readonly string PolicyFilePath =
        Path.Combine(FixtureDataDir, ZoneAdminPolicy.CharactersFileName);

    internal static ZoneAdminPolicy DefaultWorldGate { get; } = LoadDefaultGate();

    static ZoneAdminPolicy LoadDefaultGate() =>
        ZoneAdminPolicy.LoadFromEnvironment(
            FineageDeployment.Development,
            FixtureDataDir,
            adminEnvText: "1");

    internal static ZoneAdminPolicy FromGrants(
        IEnumerable<string>? accountIds,
        IReadOnlyDictionary<string, string>? roles = null,
        FineageDeployment environment = FineageDeployment.Development,
        bool enabled = true) =>
        ZoneAdminPolicy.FromGrants(
            accountIds,
            roles,
            environment,
            enabled,
            PolicyFilePath);
}