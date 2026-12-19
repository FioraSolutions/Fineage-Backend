using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Fineage.Net.Tests;

/// <summary>Records <c>fineage.connections.tls_handshake_failed</c> for one <c>endpoint</c> tag only.</summary>
sealed class TlsHandshakeFailedMetricListener : IDisposable
{
    readonly MeterListener _listener;
    readonly string _endpoint;
    readonly ConcurrentDictionary<string, long> _counts = new(StringComparer.Ordinal);

    public TlsHandshakeFailedMetricListener(string endpoint)
    {
        _endpoint = endpoint;
        _listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Name == "fineage.connections.tls_handshake_failed")
                    meterListener.EnableMeasurementEvents(instrument);
            },
        };
        _listener.SetMeasurementEventCallback<long>(OnMeasurement);
        _listener.Start();
    }

    void OnMeasurement(Instrument instrument, long measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
    {
        string? ep = null;
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == "endpoint")
                ep = tag.Value?.ToString();
        }

        if (ep != null && string.Equals(ep, _endpoint, StringComparison.Ordinal))
            _counts.AddOrUpdate(ep, measurement, (_, prior) => prior + measurement);
    }

    public long CountForEndpoint() => _counts.GetValueOrDefault(_endpoint);

    public void Dispose() => _listener.Dispose();
}