using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Real TCP loopback zone hosts (<see cref="NetZoneHost"/>, <see cref="NetMoveVisibilityRig"/>). Each host starts a listener,
/// fan-out stripes, persist workers, and command pumps; when these classes ran in parallel with hundreds of other
/// collections the runner oversubscribed the machine and handshakes missed wall-clock deadlines (#1234).
/// </summary>
[CollectionDefinition(nameof(NetLoopbackWireCollection), DisableParallelization = true)]
[Trait("Category", "Integration")]
public sealed class NetLoopbackWireCollection;