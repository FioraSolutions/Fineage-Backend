namespace Fineage.QaBots.Sdk;

/// <summary>Per-bot global spacing for <see cref="Fineage.Net.Contract.NetOpcode.PickupRequest"/> (zone economy rate limit).</summary>
public sealed class QaPickupRequestPacer
{
    public static readonly TimeSpan MinSpacing = TimeSpan.FromMilliseconds(500);

    readonly TimeProvider _time;
    readonly object _gate = new();
    DateTimeOffset _nextAllowedUtc = DateTimeOffset.MinValue;

    public QaPickupRequestPacer(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public async Task WaitForSlotAsync(CancellationToken ct)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                DateTimeOffset now = _time.GetUtcNow();
                if (now >= _nextAllowedUtc)
                {
                    _nextAllowedUtc = now + MinSpacing;
                    return;
                }

                wait = _nextAllowedUtc - now;
            }

            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, _time, ct).ConfigureAwait(false);
        }
    }
}