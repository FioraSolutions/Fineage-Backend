using System.Diagnostics;

namespace Fineage.QaBots.Soak;

/// <summary>Detects QA runner thread/scheduling overload during large fleets.</summary>
public sealed class QaRunnerOverloadMonitor : IAsyncDisposable
{
    readonly int _lagLimitMs;
    readonly CancellationTokenSource _cts = new();
    Task? _loop;
    double _observedMaxLagMs;
    long _maxRss;

    public QaRunnerOverloadMonitor(int maxSchedulerLagMs) => _lagLimitMs = maxSchedulerLagMs;

    public void Start()
    {
        _loop = Task.Run(async () =>
        {
            var process = Process.GetCurrentProcess();
            var last = DateTimeOffset.UtcNow;
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(1000, _cts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                var now = DateTimeOffset.UtcNow;
                double lagMs = (now - last).TotalMilliseconds - 1000.0;
                if (lagMs > _observedMaxLagMs)
                    _observedMaxLagMs = lagMs;
                last = now;
                try
                {
                    process.Refresh();
                    long rss = process.WorkingSet64;
                    if (rss > _maxRss)
                        _maxRss = rss;
                }
                catch
                {
                    /* ignore */
                }
            }
        });
    }

    public (bool Ok, string? Detail, double MaxLagMs, long MaxRss) Finish()
    {
        if (_observedMaxLagMs > _lagLimitMs)
        {
            return (
                false,
                $"runner scheduler lag peaked at {_observedMaxLagMs:0} ms (limit {_lagLimitMs} ms)",
                _observedMaxLagMs,
                _maxRss);
        }

        return (true, null, _observedMaxLagMs, _maxRss);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null)
        {
            try
            {
                await _loop;
            }
            catch
            {
                /* ignore */
            }
        }

        _cts.Dispose();
    }
}