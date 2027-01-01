namespace Fineage.Zone.Spawns;

/// <summary>
/// aCis Interlude C6 <c>L2Spawn.respawn</c>: <c>Rnd.get(-randomRespawnDelay, randomRespawnDelay) * 1000</c> ms
/// on top of the fixed <c>_respawnDelay</c>, then schedule the spawn task on the sum.
/// </summary>
public static class MobSpawnRespawn
{
    /// <summary>Inclusive symmetric jitter in seconds: delay + offset where offset ∈ [-randomSeconds, +randomSeconds].</summary>
    public static int ComputeDelaySeconds(int respawnDelaySeconds, int respawnRandomSeconds, Random rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (respawnDelaySeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(respawnDelaySeconds));
        if (respawnRandomSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(respawnRandomSeconds));
        int delay = respawnDelaySeconds;
        if (respawnRandomSeconds > 0)
        {
            int offset = rng.Next(-respawnRandomSeconds, respawnRandomSeconds + 1);
            delay += offset;
        }

        return Math.Max(1, delay);
    }

    /// <summary>Bounds of <see cref="ComputeDelaySeconds"/> for a fixed delay and jitter (inclusive).</summary>
    public static (int MinSeconds, int MaxSeconds) DelayBounds(int respawnDelaySeconds, int respawnRandomSeconds)
    {
        if (respawnDelaySeconds < 0 || respawnRandomSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(respawnDelaySeconds));
        int min = respawnDelaySeconds - respawnRandomSeconds;
        int max = respawnDelaySeconds + respawnRandomSeconds;
        return (Math.Max(1, min), Math.Max(1, max));
    }
}