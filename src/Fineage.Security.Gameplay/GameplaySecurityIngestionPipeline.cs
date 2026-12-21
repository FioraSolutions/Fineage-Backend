using System.Threading.Channels;

namespace Fineage.Security.Gameplay;

/// <summary>
/// Bounded asynchronous ingestion for gameplay security evidence. No I/O on <see cref="TryPublish"/>.
/// </summary>
public sealed class GameplaySecurityIngestionPipeline : IGameplaySecurityPublisher, IDisposable
{
    public const int DefaultQueueCapacity = 16_384;

    readonly Channel<GameplaySecurityEvent> _queue;
    readonly GameplaySecurityIngestionCounters _counters = new();
    readonly IGameplaySecurityObserver _observer;
    readonly CancellationTokenSource _cts = new();
    Thread? _thread;
    int _started;

    public GameplaySecurityIngestionPipeline(
        IGameplaySecurityObserver? observer = null,
        int queueCapacity = DefaultQueueCapacity)
    {
        if (queueCapacity < 4)
            throw new ArgumentOutOfRangeException(nameof(queueCapacity));
        _observer = observer ?? GameplaySecurityEventLogObserver.Instance;
        _queue = Channel.CreateBounded<GameplaySecurityEvent>(new BoundedChannelOptions(queueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public GameplaySecurityIngestionCounters Counters => _counters;

    public void Start()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
            return;
        _thread = new Thread(Run) { IsBackground = true, Name = "gameplay-security-ingest" };
        _thread.Start();
    }

    public bool TryPublish(in GameplaySecurityEvent securityEvent)
    {
        if (_queue.Writer.TryWrite(securityEvent))
        {
            _counters.RecordAccepted();
            return true;
        }

        _counters.RecordDroppedFull();
        return false;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _queue.Writer.TryComplete();
        if (_thread is { IsAlive: true })
            _thread.Join(TimeSpan.FromSeconds(5));
        _cts.Dispose();
    }

    void Run()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (!_queue.Reader.WaitToReadAsync(_cts.Token).AsTask().GetAwaiter().GetResult())
                    break;
                while (_queue.Reader.TryRead(out GameplaySecurityEvent ev))
                    ProcessEvent(ev);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            while (_queue.Reader.TryRead(out GameplaySecurityEvent ev))
                ProcessEvent(ev);
        }
    }

    void ProcessEvent(in GameplaySecurityEvent ev)
    {
        _counters.RecordProcessed();
        _observer.OnGameplaySecurityEvent(ev);
    }
}