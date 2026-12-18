using Fineage.Zone.World;

namespace Fineage.Zone.Tests;

internal sealed class MutableAppliedCommandReleaseObserver : IAppliedCommandReleaseObserver
{
    public Action<ZoneWorld>? Handler { get; set; }

    public void BeforeEconomyCommitAndReplies(ZoneWorld world) => Handler?.Invoke(world);
}