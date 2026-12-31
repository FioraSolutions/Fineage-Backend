namespace Fineage.QaBots.Supervisor;

internal sealed class QaSupervisorWorkQueue
{
    readonly object _gate = new();
    readonly PriorityQueue<QaSupervisorWorkItem, (int priority, long order)> _queue = new();
    long _sequence;

    public void Enqueue(QaSupervisorAnomalyRequest request, string dedupKey)
    {
        int priority = QaSupervisorClassificationPolicy.HttpCallPriority(request);
        lock (_gate)
            _queue.Enqueue(new QaSupervisorWorkItem(request, dedupKey), (priority, _sequence++));
    }

    public bool TryDequeue(out QaSupervisorWorkItem item)
    {
        lock (_gate)
            return _queue.TryDequeue(out item, out _);
    }

    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _queue.Count;
        }
    }

    public int AbandonPending()
    {
        lock (_gate)
        {
            int count = _queue.Count;
            _queue.Clear();
            return count;
        }
    }
}

internal readonly record struct QaSupervisorWorkItem(QaSupervisorAnomalyRequest Request, string DedupKey);