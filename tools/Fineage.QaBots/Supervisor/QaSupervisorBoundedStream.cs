namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorBoundedStream
{
    public static async Task<byte[]> ReadAsync(Stream body, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int total = 0;
        while (true)
        {
            int read = await body.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
            if (total > maxBytes)
                throw new InvalidOperationException($"supervisor HTTP response exceeded {maxBytes} byte limit.");
            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }
}