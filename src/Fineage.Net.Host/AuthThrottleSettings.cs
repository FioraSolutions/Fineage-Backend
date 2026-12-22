namespace Fineage.Net.Host;

/// <summary>Constants for authentication throttling (Login TCP/HTTP and ZoneAuth).</summary>
public sealed class AuthThrottleSettings
{
    public AuthThrottleSettings(
        int keyStoreCapacity,
        int failureWindowSeconds,
        int maxFailuresBeforeReject,
        int delayMillisecondsPerFailure,
        int maxDelayMilliseconds)
    {
        if (keyStoreCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(keyStoreCapacity));
        if (failureWindowSeconds < 1)
            throw new ArgumentOutOfRangeException(nameof(failureWindowSeconds));
        if (maxFailuresBeforeReject < 1)
            throw new ArgumentOutOfRangeException(nameof(maxFailuresBeforeReject));
        if (delayMillisecondsPerFailure < 0)
            throw new ArgumentOutOfRangeException(nameof(delayMillisecondsPerFailure));
        if (maxDelayMilliseconds < delayMillisecondsPerFailure)
            throw new ArgumentOutOfRangeException(nameof(maxDelayMilliseconds));

        KeyStoreCapacity = keyStoreCapacity;
        FailureWindow = TimeSpan.FromSeconds(failureWindowSeconds);
        MaxFailuresBeforeReject = maxFailuresBeforeReject;
        DelayPerFailure = TimeSpan.FromMilliseconds(delayMillisecondsPerFailure);
        MaxDelay = TimeSpan.FromMilliseconds(maxDelayMilliseconds);
    }

    /// <summary>Production and default harness limits (fixed constants, not environment-driven).</summary>
    public static AuthThrottleSettings Standard { get; } = new(
        keyStoreCapacity: 100_000,
        failureWindowSeconds: 300,
        maxFailuresBeforeReject: 20,
        delayMillisecondsPerFailure: 250,
        maxDelayMilliseconds: 30_000);

    public int KeyStoreCapacity { get; }
    public TimeSpan FailureWindow { get; }
    public int MaxFailuresBeforeReject { get; }
    public TimeSpan DelayPerFailure { get; }
    public TimeSpan MaxDelay { get; }
}