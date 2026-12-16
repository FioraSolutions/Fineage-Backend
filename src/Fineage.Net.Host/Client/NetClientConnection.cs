using System.Net.Sockets;
using System.Threading.Channels;
using Fineage.Net.Contract;
using Fineage.Net.Host;

namespace Fineage.Net.Client;

/// <summary>
/// Outbound client over TCP: bounded inbox and framing without server admission or pre-auth guards.
/// </summary>
public sealed class NetClientConnection : IAsyncDisposable
{
    readonly TcpClient? _client;
    readonly Stream _stream;
    readonly Channel<PacketEnvelope> _inbox;
    readonly CommandDeduper _deduper = new();

    public NetClientConnection(TcpClient client, int inboxCapacity)
        : this(client, client.GetStream(), inboxCapacity)
    {
    }

    public NetClientConnection(TcpClient client, Stream transport, int inboxCapacity)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(transport);
        _client = client;
        _stream = transport;
        _inbox = Channel.CreateBounded<PacketEnvelope>(new BoundedChannelOptions(inboxCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<PacketEnvelope> Inbox => _inbox.Reader;

    public Task RunReadLoopAsync(CancellationToken ct) =>
        ClientNetInbound.ReadFramesAsync(_stream, AcceptFrameAsync, ct);

    public Task SendAsync(ushort opcode, byte[] payload, uint requestSequence = 0, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled(ct);
        if (payload.Length > PacketEnvelope.MaxPayloadBytes)
            return Task.CompletedTask;
        return NetFraming.WriteAsync(_stream, new PacketEnvelope
        {
            Opcode = opcode,
            RequestSequence = requestSequence,
            Payload = payload
        }, ct);
    }

    ValueTask AcceptFrameAsync(PacketEnvelope envelope, CancellationToken ct)
    {
        if (!NetProtocol.AcceptsFrame(envelope))
            return ValueTask.CompletedTask;
        if (envelope.Payload.Length > PacketEnvelope.MaxPayloadBytes)
            return ValueTask.CompletedTask;
        if (!_deduper.TryAccept(envelope.RequestSequence))
            return ValueTask.CompletedTask;
        return _inbox.Writer.WriteAsync(envelope, ct);
    }

    public async ValueTask DisposeAsync()
    {
        _inbox.Writer.TryComplete();
        await _stream.DisposeAsync().ConfigureAwait(false);
        _client?.Dispose();
        await ValueTask.CompletedTask;
    }
}