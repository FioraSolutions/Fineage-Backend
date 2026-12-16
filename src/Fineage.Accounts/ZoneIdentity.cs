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
        return string.IsNullOrWhiteSpace(configured) ? "zone-1" : configured.Trim();
    }
}