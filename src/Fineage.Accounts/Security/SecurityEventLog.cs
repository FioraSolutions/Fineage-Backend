using Microsoft.Extensions.Logging;

namespace Fineage.Accounts.Security;

/// <summary>
/// Shared security event pipeline (SEC-11). All §3.7 observability events go through this type; passwords, tokens,
/// and request bodies never enter the field list.
/// </summary>
public static class SecurityEventLog
{
    public const string Category = "Fineage.Security";

    static readonly object Gate = new();
    static SecurityClientIpHasher? _ipHasher;

    public static void EnsureConfigured() => SecurityEventConfiguration.EnsureConfigured();

    public static void Write(SecurityEvent securityEvent)
    {
        ArgumentNullException.ThrowIfNull(securityEvent);
        SecurityClientIpHasher hasher = Hasher;
        (string Key, object? Value)[] fields = securityEvent.ToLogFields(hasher);
        FineageLogging.Write(Category, "information", securityEvent.Kind, fields);
    }

    /// <summary>Formats the same line production logging uses (behavioral tests).</summary>
    public static string FormatKeyValueLine(SecurityEvent securityEvent, SecurityClientIpHasher ipHasher)
    {
        ArgumentNullException.ThrowIfNull(securityEvent);
        ArgumentNullException.ThrowIfNull(ipHasher);
        (string Key, object? Value)[] fields = securityEvent.ToLogFields(ipHasher);
        return FineageLogging.FormatKeyValue(LogLevel.Information, Category, securityEvent.Kind, fields);
    }

    static SecurityClientIpHasher Hasher
    {
        get
        {
            if (_ipHasher != null)
                return _ipHasher;
            lock (Gate)
            {
                _ipHasher ??= SecurityClientIpHasher.LoadRequiredFromEnvironment();
                return _ipHasher;
            }
        }
    }
}