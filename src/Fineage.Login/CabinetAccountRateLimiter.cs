using Fineage.Game.Punishment;
using Fineage.Net.Host;

namespace Fineage.Login;

/// <summary>Per-account cabinet traffic after successful web token validation (no IP limit on Login).</summary>
public sealed class CabinetAccountRateLimiter
{
    public const int MaxRequestsPerAccount = 120;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    readonly BoundedKeyedLimiter _limiter;
    readonly TimeProvider _time;

    public CabinetAccountRateLimiter(BoundedKeyedLimiter limiter, TimeProvider time)
    {
        _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public bool TryConsume(string canonicalAccount)
    {
        string key = $"cabinet:account:{AccountLoginNames.Require(canonicalAccount)}";
        return _limiter.TryConsumeAll(
            _time,
            [new BoundedKeyedLimiter.WindowLimit(key, MaxRequestsPerAccount)],
            Window);
    }
}