namespace Fineage.Net.Host;

/// <summary>Fixed TCP admission and pre-authentication limits (no environment overrides).</summary>
public static class TcpConnectionAdmissionSettings
{
    /// <summary>Concurrent connections allowed from one remote IP (NAT: many players share one address).</summary>
    public const int MaxConcurrentPerIp = 48;

    /// <summary>Concurrent connections allowed from one IPv4 /24 or IPv6 /64.</summary>
    public const int MaxConcurrentPerSubnet = 256;

    /// <summary>Distinct keys stored in <see cref="BoundedKeyedLimiter"/> before TTL eviction.</summary>
    public const int KeyStoreCapacity = 16_384;

    /// <summary>Evict idle keys with zero occupancy after this interval.</summary>
    public static readonly TimeSpan KeyEntryTimeToLive = TimeSpan.FromMinutes(10);

    /// <summary>Absolute time from accept until Login Hello+Auth or Zone ZoneAuth completes.</summary>
    public static readonly TimeSpan PreAuthenticationDeadline = TimeSpan.FromSeconds(15);

    /// <summary>Inbound bytes allowed before transport authentication completes.</summary>
    public const int PreAuthenticationMaxBytes = 8192;

    /// <summary>Close when an incomplete frame sits in the inbound pipe longer than this.</summary>
    public static readonly TimeSpan PartialFrameAssemblyDeadline = TimeSpan.FromSeconds(10);
}