using Fineage.Game;

namespace Fineage.Accounts;

/// <summary>
/// Zone process identity for handoff tickets and session leases (<c>FINEAGE_ZONE_ID</c>).
/// Login and Zone must agree on the id written into <c>zone_tickets.zone_id</c>.
/// </summary>
public static class ZoneIdentity
{
    public const string Variable = "FINEAGE_ZONE_ID";

    public static string Resolve()
    {
        string? configured = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"{Variable} is required; set it in fineage.env and dev scripts (no in-code default).");
        }

        if (FineageEnvironment.Resolve() == FineageDeployment.Production
            && configured.Trim().Equals("zone-1", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{Variable} must be an explicit production id, not the documentation placeholder 'zone-1'.");
        }

        return configured.Trim();
    }
}