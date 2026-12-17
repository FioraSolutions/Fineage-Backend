using System.Buffers;
using System.IO.Pipelines;
using Fineage.Net.Contract;

namespace Fineage.Net.Client;

/// <summary>Client-side inbound framing (no partial-frame assembly deadline).</summary>
public static class ClientNetInbound
{
    public static Task ReadFramesAsync(
        Stream stream,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct)
        => ReadFramesAsync(stream, onFrame, ct, bufferSize: -1, minimumReadSize: -1);

    public static async Task ReadFramesAsync(
        Stream stream,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        int bufferSize,
        int minimumReadSize)
    {
        PipeReader reader = PipeReader.Create(stream, new StreamPipeReaderOptions(
            bufferSize: bufferSize,
            minimumReadSize: minimumReadSize,
            leaveOpen: true));
        try
        {
            await ReadFramesAsync(reader, onFrame, ct).ConfigureAwait(false);
        }
        finally
        {
            await reader.CompleteAsync().ConfigureAwait(false);
        }
    }

    public static async Task ReadFramesAsync(
        PipeReader reader,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            ReadResult result = await reader.ReadAsync(ct).ConfigureAwait(false);
            ReadOnlySequence<byte> buffer = result.Buffer;
            try
            {
                string? error = null;
                while (NetFraming.TryReadFrame(buffer, out PacketEnvelope? envelope, out error, out SequencePosition end))
                {
                    buffer = buffer.Slice(end);
                    await onFrame(envelope!, ct).ConfigureAwait(false);
                }

                if (error != null)
                    throw new InvalidOperationException(error);
            }
            finally
            {
                reader.AdvanceTo(buffer.Start, buffer.End);
            }

            if (result.IsCompleted || result.IsCanceled)
                break;
        }
    }
}