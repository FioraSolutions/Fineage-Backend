namespace Fineage.Accounts;

/// <summary>HMAC hasher and TTL for device remember-me tokens (SEC-14).</summary>
public sealed class DeviceTokenPolicy
{
    public DeviceTokenPolicy(DeviceTokenHasher hasher, TimeSpan ttl)
    {
        Hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "Device token TTL must be positive.");
        Ttl = ttl;
    }

    public DeviceTokenHasher Hasher { get; }
    public TimeSpan Ttl { get; }

    public static DeviceTokenPolicy LoadRequiredFromEnvironment() =>
        new(DeviceTokenHasher.LoadRequiredFromEnvironment(), DeviceTokenConfiguration.ReadRequiredTtl());
}