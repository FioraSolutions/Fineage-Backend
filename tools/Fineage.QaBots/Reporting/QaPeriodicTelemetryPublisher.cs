namespace Fineage.QaBots.Reporting;

/// <summary>Publishes a telemetry snapshot on a fixed interval until cancelled.</summary>
public static class QaPeriodicTelemetryPublisher
{
    public static async Task RunAsync(
        Func<CancellationToken, Task> publish,
        TimeSpan interval,
        CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        await publish(ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }

            await publish(ct).ConfigureAwait(false);
        }
    }
}