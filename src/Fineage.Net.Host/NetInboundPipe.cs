using System.Buffers;
using System.IO.Pipelines;
using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>
/// Server inbound framing for one connection. Partial frames are bounded by <see cref="PartialFrameAssemblyGuard"/>.
/// </summary>
public static class NetInboundPipe
{
    public static Task ReadFramesAsync(
        Stream stream,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        PartialFrameAssemblyGuard partialAssembly)
        => ReadFramesAsync(stream, onFrame, ct, bufferSize: -1, minimumReadSize: -1, partialAssembly);

    /// <param name="bufferSize">Pipe segment size. <c>-1</c> is the pipe default. Tests pass <c>1</c> so each read yields one byte.</param>
    /// <param name="minimumReadSize">Bytes the pipe gathers before returning. <c>-1</c> is the pipe default.</param>
    public static Task ReadFramesAsync(
        Stream stream,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        int bufferSize,
        int minimumReadSize,
        PartialFrameAssemblyGuard partialAssembly)
    {
        ArgumentNullException.ThrowIfNull(partialAssembly);
        PipeReader reader = PipeReader.Create(stream, new StreamPipeReaderOptions(
            bufferSize: bufferSize,
            minimumReadSize: minimumReadSize,
            leaveOpen: true));
        return ReadPipeAsync(reader, onFrame, ct, partialAssembly);
    }

    public static Task ReadFramesAsync(
        PipeReader reader,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        PartialFrameAssemblyGuard partialAssembly)
    {
        ArgumentNullException.ThrowIfNull(partialAssembly);
        return ReadPipeAsync(reader, onFrame, ct, partialAssembly);
    }

    static async Task ReadPipeAsync(
        PipeReader reader,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        PartialFrameAssemblyGuard partialAssembly)
    {
        try
        {
            await ReadCoreAsync(reader, onFrame, ct, partialAssembly).ConfigureAwait(false);
        }
        finally
        {
            await reader.CompleteAsync().ConfigureAwait(false);
        }
    }

    static async Task ReadCoreAsync(
        PipeReader reader,
        Func<PacketEnvelope, CancellationToken, ValueTask> onFrame,
        CancellationToken ct,
        PartialFrameAssemblyGuard partialAssembly)
    {
        while (!ct.IsCancellationRequested)
        {
            ReadResult result = await reader.ReadAsync(ct).ConfigureAwait(false);
            ReadOnlySequence<byte> buffer = result.Buffer;
            try
            {
                string? error = null;
                bool deliveredFrame = false;
                while (NetFraming.TryReadFrame(buffer, out PacketEnvelope? envelope, out error, out SequencePosition end))
                {
                    buffer = buffer.Slice(end);
                    deliveredFrame = true;
                    partialAssembly.NoteCompleteFrame();
                    await onFrame(envelope!, ct).ConfigureAwait(false);
                }

                if (error != null)
                    throw new InvalidOperationException(error);

                if (!deliveredFrame && buffer.Length > 0)
                    partialAssembly.NotePartialFrame();
                else if (buffer.Length == 0)
                    partialAssembly.NoteCompleteFrame();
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