using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Tests that assign <see cref="Fineage.Net.Host.NetConnection.OutboundTrace"/> must not run in parallel:
/// the hook is process-wide and another collection's loopback traffic would make assertions flaky.
/// </summary>
[CollectionDefinition(nameof(NetOutboundTraceCollection), DisableParallelization = true)]
public sealed class NetOutboundTraceCollection;