namespace Fineage.Zone;

/// <summary>
/// Per-world attack wire toggles. Extended polearm splash on <see cref="Fineage.Net.Contract.NetOpcode.AttackState"/>
/// stays off until operators and clients are ready (<see cref="EnableExtendedAttackSplashVariable"/>).
/// </summary>
public sealed class AttackWireSettings
{
    public const string EnableExtendedAttackSplashVariable = "FINEAGE_ENABLE_EXTENDED_ATTACK_SPLASH";

    /// <summary>
    /// When true, polearm swings attach per-target splash rows on the Attack extended wire tail (CL-6).
    /// Default false: same 53-byte single-hit frame as legacy production.
    /// </summary>
    public bool EnableExtendedAttackSplash { get; init; }

    public static AttackWireSettings Default { get; } = new();

    public static AttackWireSettings FromEnvironment() => new()
    {
        EnableExtendedAttackSplash =
            ParseEnableFlag(Environment.GetEnvironmentVariable(EnableExtendedAttackSplashVariable))
    };

    public static bool ParseEnableFlag(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var token = text.Trim();
        return token == "1"
               || token.Equals("true", StringComparison.OrdinalIgnoreCase)
               || token.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}