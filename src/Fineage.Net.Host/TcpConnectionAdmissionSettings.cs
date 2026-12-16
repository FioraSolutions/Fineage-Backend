namespace Fineage.Net.Host;

/// <summary>Fixed TCP admission and pre-authentication limits (no environment overrides).</summary>
public sealed class TcpConnectionAdmissionSettings
{
    public TcpConnectionAdmissionSettings(
        int maxConcurrentPerIp,
        int maxConcurrentPerSubnet,
        int keyStoreCapacity,
        TimeSpan keyEntryTimeToLive,
        TimeSpan preAuthenticationDeadline,
        int preAuthenticationMaxBytes,
        TimeSpan partialFrameAssemblyDeadline)
    {
        if (maxConcurrentPerIp < 1)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentPerIp));
        if (maxConcurrentPerSubnet < 1)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentPerSubnet));
        if (keyStoreCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(keyStoreCapacity));
        if (keyEntryTimeToLive <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(keyEntryTimeToLive));
        if (preAuthenticationDeadline <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(preAuthenticationDeadline));
        if (preAuthenticationMaxBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(preAuthenticationMaxBytes));
        if (partialFrameAssemblyDeadline <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(partialFrameAssemblyDeadline));

        MaxConcurrentPerIp = maxConcurrentPerIp;
        MaxConcurrentPerSubnet = maxConcurrentPerSubnet;
        KeyStoreCapacity = keyStoreCapacity;
        KeyEntryTimeToLive = keyEntryTimeToLive;
        PreAuthenticationDeadline = preAuthenticationDeadline;
        PreAuthenticationMaxBytes = preAuthenticationMaxBytes;
        PartialFrameAssemblyDeadline = partialFrameAssemblyDeadline;
    }

    /// <summary>Production Login/Zone listeners (strict per-IP and per-subnet caps).</summary>
    public static TcpConnectionAdmissionSettings ProductionListen { get; } = new(
        maxConcurrentPerIp: 48,
        maxConcurrentPerSubnet: 256,
        keyStoreCapacity: 16_384,
        keyEntryTimeToLive: TimeSpan.FromMinutes(10),
        preAuthenticationDeadline: TimeSpan.FromSeconds(15),
        preAuthenticationMaxBytes: 8192,
        partialFrameAssemblyDeadline: TimeSpan.FromSeconds(10));

    /// <summary>
    /// Harnesses that open many concurrent connections from one loopback address (parallel test collections, load bots).
    /// Timing limits match production; only connection fan-out caps are raised.
    /// </summary>
    public static TcpConnectionAdmissionSettings HighConnectionFanout { get; } = new(
        maxConcurrentPerIp: 4096,
        maxConcurrentPerSubnet: 16_384,
        keyStoreCapacity: 32_768,
        keyEntryTimeToLive: TimeSpan.FromMinutes(10),
        preAuthenticationDeadline: TimeSpan.FromSeconds(15),
        preAuthenticationMaxBytes: 8192,
        partialFrameAssemblyDeadline: TimeSpan.FromSeconds(10));

    public int MaxConcurrentPerIp { get; }
    public int MaxConcurrentPerSubnet { get; }
    public int KeyStoreCapacity { get; }
    public TimeSpan KeyEntryTimeToLive { get; }
    public TimeSpan PreAuthenticationDeadline { get; }
    public int PreAuthenticationMaxBytes { get; }
    public TimeSpan PartialFrameAssemblyDeadline { get; }
}