using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Sdk;

/// <summary>Last <see cref="Capacity"/> high-signal events (behaviors, rejects, deaths, XP). Not time-trimmed.</summary>
public sealed class QaHighSignalRingBuffer
{
    public const int Capacity = 20;

    readonly object _gate = new();
    readonly Queue<QaHighSignalEntry> _entries = new();

    public void Record(string kind, string name, string detail, DateTimeOffset at)
    {
        string safe = QaSecretRedactor.Redact(detail);
        lock (_gate)
        {
            while (_entries.Count >= Capacity)
                _entries.Dequeue();
            _entries.Enqueue(new QaHighSignalEntry(at, kind, name, safe));
        }
    }

    public IReadOnlyList<QaHighSignalEntry> Snapshot()
    {
        lock (_gate)
            return _entries.ToArray();
    }
}