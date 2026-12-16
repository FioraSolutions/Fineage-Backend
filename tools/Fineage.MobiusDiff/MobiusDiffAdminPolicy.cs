using Fineage.Game;
using Fineage.Zone;
using Fineage.Zone.Security;

namespace Fineage.MobiusDiff;

/// <summary>Explicit admin gate for MobiusDiff probes (repo data dir, admin env off).</summary>
static class MobiusDiffAdminPolicy
{
    internal static ZoneAdminPolicy DefaultWorldGate { get; } = Load();

    static ZoneAdminPolicy Load()
    {
        string? dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameData.FindDataDirectory(Directory.GetCurrentDirectory());
        if (dataDir == null)
            throw new InvalidOperationException("data directory not found; cannot load admin allowlist for MobiusDiff probe");
        return ZoneAdminPolicy.LoadFromEnvironment(
            FineageDeployment.Development,
            dataDir,
            adminEnvText: "0");
    }
}