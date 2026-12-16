using System.Runtime.InteropServices;

namespace Fineage.Game.Persistence;

/// <summary>
/// Durable filesystem steps for atomic replacement: exclusive write-through temp, same-directory rename, directory fsync.
/// Production uses <see cref="OsDurableFileOps"/>; tests supply a delegating implementation to fault-inject on a step.
/// </summary>
public interface IDurableFileOps
{
    void WriteExclusiveWithFlushToDisk(string path, Action<Stream> write);

    void AtomicReplace(string tempPath, string targetPath);

    void SyncDirectory(string directoryPath);
}

/// <summary>Production durable file operations (POSIX directory fsync where supported).</summary>
public sealed class OsDurableFileOps : IDurableFileOps
{
    public void WriteExclusiveWithFlushToDisk(string path, Action<Stream> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(write);

        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            Options = FileOptions.WriteThrough
        });
        write(stream);
        stream.Flush(flushToDisk: true);
    }

    public void AtomicReplace(string tempPath, string targetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tempPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    public void SyncDirectory(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        if (OperatingSystem.IsWindows())
            return;

        int fd = Native.open(directoryPath, 0);
        if (fd < 0)
            throw new IOException($"Could not open state directory '{directoryPath}' for fsync (errno {Marshal.GetLastWin32Error()}).");
        try
        {
            if (Native.fsync(fd) == 0)
                return;

            int errno = Marshal.GetLastWin32Error();
            if (errno is 22 or 95 or 45 or 102)
                return;
            throw new IOException($"Could not fsync state directory '{directoryPath}' (errno {errno}).");
        }
        finally
        {
            _ = Native.close(fd);
        }
    }

    static class Native
    {
        const string Libc = "libc";

        [DllImport(Libc, SetLastError = true)]
        internal static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport(Libc, SetLastError = true)]
        internal static extern int fsync(int fd);

        [DllImport(Libc, SetLastError = true)]
        internal static extern int close(int fd);
    }
}