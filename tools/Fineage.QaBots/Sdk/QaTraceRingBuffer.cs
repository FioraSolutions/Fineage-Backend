using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Sdk;

public sealed class QaTraceRingBuffer
{
    readonly object _gate = new();
    readonly List<QaTraceEntry> _entries = [];
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(60);

    public void Record(string direction, string opcode, string detail, DateTimeOffset at)
    {
        string safe = QaSecretRedactor.Redact(detail);
        lock (_gate)
        {
            _entries.Add(new QaTraceEntry(at, direction, opcode, safe));
            Trim(at);
        }
    }

    public IReadOnlyList<QaTraceEntry> Snapshot(DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        lock (_gate)
        {
            Trim(at);
            return _entries.ToArray();
        }
    }

    void Trim(DateTimeOffset at)
    {
        DateTimeOffset cutoff = at - Window;
        int remove = 0;
        while (remove < _entries.Count && _entries[remove].At < cutoff)
            remove++;
        if (remove > 0)
            _entries.RemoveRange(0, remove);
    }
}