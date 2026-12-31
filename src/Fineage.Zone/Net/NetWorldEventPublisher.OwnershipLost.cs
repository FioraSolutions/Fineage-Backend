using Fineage.Net.Host;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

sealed partial class NetWorldEventPublisher
{
    Func<NetConnection, string, string, CancellationToken, Task>? _rejectAsync;

    internal void BindRejectAsync(Func<NetConnection, string, string, CancellationToken, Task> rejectAsync) =>
        _rejectAsync = rejectAsync ?? throw new ArgumentNullException(nameof(rejectAsync));

    internal void DisconnectOwnershipLost(int objectId, string clientMessage) =>
        _ = DisconnectOwnershipLostAsync(objectId, clientMessage);

    async Task DisconnectOwnershipLostAsync(int objectId, string clientMessage)
    {
        if (_rejectAsync == null || !_presence.TryGet(objectId, out NetConnection conn, out _))
            return;
        await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _rejectAsync,
                "ownership_lost",
                clientMessage,
                CancellationToken.None)
            .ConfigureAwait(false);
    }
}