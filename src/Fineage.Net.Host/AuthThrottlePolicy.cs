using System.Net;

namespace Fineage.Net.Host;

/// <summary>
/// Progressive authentication throttling on IP, subnet, and IP+account keys using a shared
/// <see cref="BoundedKeyedTable{TValue}"/>. Does not lock out an account globally: another IP may still log in.
/// </summary>
public sealed class AuthThrottlePolicy
{
    readonly AuthThrottleSettings _settings;
    readonly TimeProvider _time;
    readonly BoundedKeyedTable<ThrottleState> _states;

    public AuthThrottlePolicy(AuthThrottleSettings settings, TimeProvider time)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _states = new BoundedKeyedTable<ThrottleState>(_settings.KeyStoreCapacity);
    }

    public int KeyCount => _states.KeyCount;

    /// <summary>Apply any progressive delay and decide whether the attempt may continue.</summary>
    public async Task<AuthThrottleVerdict> EvaluateBeforeAttemptAsync(
        EndPoint? remote,
        string accountThrottleKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accountThrottleKey))
            throw new ArgumentException("auth_throttle_account_key_required", nameof(accountThrottleKey));

        if (remote == null)
            throw new ArgumentException("auth_throttle_remote_required", nameof(remote));

        if (!TcpPeerKeys.TryGetLimiterKeys(remote, out string ipKey, out string subnetKey))
            throw new InvalidOperationException($"auth_throttle_remote_not_ip: remote={remote}");

        string ipAccountKey = ComposeIpAccountKey(ipKey, accountThrottleKey);
        long nowMs = _time.GetUtcNow().ToUnixTimeMilliseconds();

        TimeSpan delay = TimeSpan.Zero;
        delay = Max(delay, DelayForKey(ipKey, nowMs));
        delay = Max(delay, DelayForKey(subnetKey, nowMs));
        delay = Max(delay, DelayForKey(ipAccountKey, nowMs));

        // Hard reject only on IP+account so a shared NAT is not locked out by other tenants' failures.
        if (IsRejected(ipAccountKey, nowMs))
            return AuthThrottleVerdict.Reject;

        if (delay > TimeSpan.Zero)
            await TimeProviderAwait.Delay(_time, delay, cancellationToken).ConfigureAwait(false);

        return AuthThrottleVerdict.Allow;
    }

    public void RegisterFailure(EndPoint? remote, string accountThrottleKey)
    {
        if (remote == null || string.IsNullOrWhiteSpace(accountThrottleKey))
            return;

        if (!TcpPeerKeys.TryGetLimiterKeys(remote, out string ipKey, out string subnetKey))
            return;

        string ipAccountKey = ComposeIpAccountKey(ipKey, accountThrottleKey.Trim());
        long nowMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
        RecordFailure(ipKey, nowMs);
        RecordFailure(subnetKey, nowMs);
        RecordFailure(ipAccountKey, nowMs);
    }

    public void RegisterSuccess(EndPoint? remote, string accountThrottleKey)
    {
        if (remote == null || string.IsNullOrWhiteSpace(accountThrottleKey))
            return;

        if (!TcpPeerKeys.TryGetLimiterKeys(remote, out string ipKey, out string subnetKey))
            return;

        string ipAccountKey = ComposeIpAccountKey(ipKey, accountThrottleKey.Trim());
        _states.Remove(ipAccountKey);
        // Successful auth from this IP eases shared NAT / subnet counters so neighbors are not stuck.
        _states.Remove(ipKey);
        _states.Remove(subnetKey);
    }

    static string ComposeIpAccountKey(string ipKey, string accountThrottleKey) =>
        $"ipa:{ipKey}|{accountThrottleKey}";

    void RecordFailure(string key, long nowMs)
    {
        ThrottleState state = _states.GetOrAdd(key, static () => new ThrottleState());
        lock (state.Sync)
        {
            if (nowMs - state.WindowStartMs > _settings.FailureWindow.TotalMilliseconds)
            {
                state.WindowStartMs = nowMs;
                state.Failures = 1;
                return;
            }

            state.Failures++;
        }
    }

    TimeSpan DelayForKey(string key, long nowMs)
    {
        ThrottleState state = _states.GetOrAdd(key, static () => new ThrottleState());
        int failures;
        lock (state.Sync)
        {
            if (nowMs - state.WindowStartMs > _settings.FailureWindow.TotalMilliseconds)
                return TimeSpan.Zero;
            failures = state.Failures;
        }

        if (failures <= 0)
            return TimeSpan.Zero;

        long delayMs = failures * (long)_settings.DelayPerFailure.TotalMilliseconds;
        if (delayMs > _settings.MaxDelay.TotalMilliseconds)
            delayMs = (long)_settings.MaxDelay.TotalMilliseconds;
        return TimeSpan.FromMilliseconds(delayMs);
    }

    bool IsRejected(string key, long nowMs)
    {
        ThrottleState state = _states.GetOrAdd(key, static () => new ThrottleState());
        lock (state.Sync)
        {
            if (nowMs - state.WindowStartMs > _settings.FailureWindow.TotalMilliseconds)
                return false;
            return state.Failures >= _settings.MaxFailuresBeforeReject;
        }
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;

    sealed class ThrottleState
    {
        public object Sync { get; } = new();
        public long WindowStartMs;
        public int Failures;
    }
}

public enum AuthThrottleVerdict
{
    Allow,
    Reject
}