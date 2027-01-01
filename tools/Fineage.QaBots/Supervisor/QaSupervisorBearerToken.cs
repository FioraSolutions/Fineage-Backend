namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorBearerToken
{
    public const int MinLength = 16;
    public const int MaxLength = 256;

    public static string ValidateAndNormalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN is required for http mode.");

        string token = raw.Trim();
        if (token.Length is < MinLength or > MaxLength)
            throw new InvalidOperationException("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN has invalid length.");

        foreach (char c in token)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
                continue;
            throw new InvalidOperationException("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN has invalid characters.");
        }

        return token;
    }
}