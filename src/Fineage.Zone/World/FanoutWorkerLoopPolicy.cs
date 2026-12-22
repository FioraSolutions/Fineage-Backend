namespace Fineage.Zone.World;

/// <summary>Pacing injected into <see cref="FanoutDispatcher"/>'s worker loop (production uses <see cref="None"/>).</summary>
internal interface IFanoutWorkerLoopPolicy
{
    void WaitBeforeDequeue(CancellationToken cancellationToken);

    void DelayAfterDequeue();
}

internal sealed class NoOpFanoutWorkerLoopPolicy : IFanoutWorkerLoopPolicy
{
    public static readonly NoOpFanoutWorkerLoopPolicy Instance = new();

    public void WaitBeforeDequeue(CancellationToken cancellationToken) { }

    public void DelayAfterDequeue() { }
}

/// <summary>Holds the worker or slows batch processing so backpressure tests can observe queue growth.</summary>
internal sealed class ConfigurableFanoutWorkerLoopPolicy : IFanoutWorkerLoopPolicy
{
    public ManualResetEventSlim? HoldBeforeRead { get; init; }

    public TimeSpan BatchDelay { get; init; }

    public void WaitBeforeDequeue(CancellationToken cancellationToken) =>
        HoldBeforeRead?.Wait(cancellationToken);

    public void DelayAfterDequeue()
    {
        if (BatchDelay > TimeSpan.Zero)
            Thread.Sleep(BatchDelay);
    }
}