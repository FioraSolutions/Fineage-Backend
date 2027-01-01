using System.Security.Cryptography;
using System.Text;

namespace Fineage.QaBots.Panel;

public static class QaPanelAuth
{
    public const string PanelTokenEnvironmentVariable = "FINEAGE_QA_PANEL_TOKEN";
    public const string DisableAuthEnvironmentVariable = "QA_PANEL_DISABLE_AUTH";

    public static bool IsLoopbackAuthDisabled(string bindAddress, string? panelToken)
    {
        if (!IsLoopbackBind(bindAddress))
            return false;
        string? flag = Environment.GetEnvironmentVariable(DisableAuthEnvironmentVariable);
        if (string.Equals(flag, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.IsNullOrWhiteSpace(panelToken);
    }

    public static bool TryValidateBearer(
        string? authorizationHeader,
        string expectedToken,
        out string failureReason,
        bool allowMissingOnLoopback = false)
    {
        failureReason = "";
        if (allowMissingOnLoopback && string.IsNullOrWhiteSpace(authorizationHeader))
            return true;

        if (string.IsNullOrEmpty(expectedToken))
        {
            failureReason = "panel token not configured";
            return false;
        }

        if (string.IsNullOrWhiteSpace(authorizationHeader)
            || !authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            failureReason = "missing bearer token";
            return false;
        }

        string provided = authorizationHeader["Bearer ".Length..].Trim();
        if (!FixedTimeEqualsUtf8(provided, expectedToken))
        {
            failureReason = "invalid token";
            return false;
        }

        return true;
    }

    public static bool FixedTimeEqualsUtf8(string left, string right)
    {
        byte[] a = Encoding.UTF8.GetBytes(left);
        byte[] b = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static void ValidateStartupBind(string bindAddress, string? panelToken)
    {
        if (IsLoopbackBind(bindAddress))
            return;

        if (string.IsNullOrWhiteSpace(panelToken))
        {
            throw new InvalidOperationException(
                $"refusing to bind QA panel on a non-loopback address without {PanelTokenEnvironmentVariable}.");
        }
    }

    public static bool IsLoopbackBind(string bindAddress)
    {
        if (string.IsNullOrWhiteSpace(bindAddress))
            return true;

        string host = bindAddress;
        int colon = bindAddress.LastIndexOf(':');
        if (colon > 0 && bindAddress.IndexOf(':') == colon)
            host = bindAddress[..colon];

        return host is "127.0.0.1" or "localhost" or "::1" or "[::1]";
    }
}