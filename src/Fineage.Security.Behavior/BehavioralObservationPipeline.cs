using System.Threading.Channels;

namespace Fineage.Security.Behavior;

/// <summary>
/// Bounded asynchronous ingestion and per-character feature/score state. No I/O on the publisher path.
/// </summary>
public sealed class BehavioralObservationPipeline : IBehavioralGameplayPublisher, IDisposable
{
    public const int DefaultQueueCapacity = 16_384;

    readonly Channel<BehavioralGameplayEvent> _queue;
    readonly BehavioralIngestionCounters _counters = new();
    readonly object _stateGate = new();
    readonly Dictionary<int, BehavioralCharacterState> _characters = new();
    readonly IBehavioralRiskObserver _observer;
    readonly CancellationTokenSource _cts = new();
    Thread? _thread;
    int _started;

    public BehavioralObservationPipeline(
        IBehavioralRiskObserver? observer = null,
        int queueCapacity = DefaultQueueCapacity)
    {
        if (queueCapacity < 4)
            throw new ArgumentOutOfRangeException(nameof(queueCapacity));
        _observer = observer ?? BehavioralSecurityEventRiskObserver.Instance;
        _queue = Channel.CreateBounded<BehavioralGameplayEvent>(new BoundedChannelOptions(queueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public BehavioralIngestionCounters Counters => _counters;

    public void Start()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
            return;
        _thread = new Thread(Run) { IsBackground = true, Name = "behavioral-observe" };
        _thread.Start();
    }

    public bool TryPublish(in BehavioralGameplayEvent gameplayEvent)
    {
        if (_queue.Writer.TryWrite(gameplayEvent))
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
                while (_queue.Reader.TryRead(out BehavioralGameplayEvent ev))
                    ProcessEvent(ev);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            while (_queue.Reader.TryRead(out BehavioralGameplayEvent ev))
                ProcessEvent(ev);
        }
    }

    void ProcessEvent(BehavioralGameplayEvent ev)
    {
        _counters.RecordProcessed();
        BehavioralCharacterState state;
        lock (_stateGate)
        {
            if (!_characters.TryGetValue(ev.CharacterObjectId, out state!))
            {
                state = new BehavioralCharacterState(ev.CharacterObjectId);
                _characters[ev.CharacterObjectId] = state;
            }

            if (ev.Kind == BehavioralGameplayEventKind.SessionLeave)
                _characters.Remove(ev.CharacterObjectId);
            else
                state.Apply(ev);

            _counters.SetCharactersTracked(_characters.Count);
        }

        if (ev.Kind == BehavioralGameplayEventKind.SessionLeave)
            return;

        if (!state.TryScore(ev.UnixMilliseconds, out BehavioralRiskObservation? observation) || observation is null)
            return;

        _observer.OnRiskObserved(observation.Value);
    }

    /// <summary>Test hook: process one event on the caller thread without starting the worker.</summary>
    internal void ProcessEventForTests(BehavioralGameplayEvent ev) => ProcessEvent(ev);
}