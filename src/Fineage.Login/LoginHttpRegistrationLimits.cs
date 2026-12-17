namespace Fineage.Login;

/// <summary>Fixed registration policy for landing HTTP (constants in code, not env).</summary>
public static class LoginHttpRegistrationLimits
{
    public const int MaxBodyBytes = 8192;
    public const int KeyStoreCapacity = 4096;
    public const int MaxRegistrationsPerIp = 5;
    public const int MaxRegistrationsPerSubnet = 20;
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);
}