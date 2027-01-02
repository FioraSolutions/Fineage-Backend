namespace Fineage.Zone.Admin;

public static class ZoneAdminHttpSettings
{
    public const string PortVariable = "FINEAGE_ZONE_ADMIN_HTTP_PORT";
    public const string LoginKickUrlVariable = "FINEAGE_LOGIN_ADMIN_KICK_URL";

    public static int ResolvePort(string? raw, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
            return 0;
        raw = raw.Trim();
        if (!int.TryParse(raw, out int port) || port is < 0 or > 65535)
        {
            error = $"'{raw}' is not a valid TCP port";
            return 0;
        }

        return port;
    }
}