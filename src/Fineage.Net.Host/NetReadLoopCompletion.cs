namespace Fineage.Net.Host;

/// <summary>How the inbound read loop finished. Never signaled via a thrown exception on the read task.</summary>
public enum NetReadLoopCompletion
{
    EndOfStream,
    SessionCancelled,
    ClientDisconnected,
    FramingError,
}