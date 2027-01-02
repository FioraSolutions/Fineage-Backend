using Fineage.Accounts;
using Fineage.Game.Admin;
using Fineage.Zone.Security;
using Microsoft.AspNetCore.Http;

namespace Fineage.Zone.Admin;

public sealed class ZoneAdminHttpAuth(
    string? serviceToken,
    ZoneAdminPolicy adminPolicy,
    DeviceTokenValidator? webTokens)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(serviceToken);

    public bool TryAuthorize(HttpRequest request, out int statusCode, out string error)
    {
        statusCode = StatusCodes.Status401Unauthorized;
        error = "unauthorized";
        if (!Enabled)
        {
            statusCode = StatusCodes.Status403Forbidden;
            error = "admin_http_disabled";
            return false;
        }

        string? authorization = request.Headers.Authorization;
        if (AdminHttpBearerAuth.TryValidate(authorization, serviceToken, out _))
            return true;

        if (webTokens != null
            && TryAuthorizeWebAdmin(authorization, request.Headers["X-Fineage-Device-Id"], request.Headers["X-Fineage-Account"]))
            return true;

        error = "invalid_bearer";
        return false;
    }

    bool TryAuthorizeWebAdmin(string? bearer, string? deviceId, string? claimedAccount)
    {
        if (!adminPolicy.Enabled)
            return false;
        DeviceTokenValidator.Result auth = webTokens!.AuthenticateWeb(bearer, deviceId, claimedAccount);
        if (auth.Kind != DeviceTokenValidator.Outcome.Authorized || auth.Account is not { } account)
            return false;
        return adminPolicy.RoleOf(account) >= AdminRole.Admin;
    }
}