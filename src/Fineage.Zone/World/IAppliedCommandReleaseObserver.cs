namespace Fineage.Zone.World;

/// <summary>
/// Hook on the simulation thread between command apply and economy commit / reply release (#1114).
/// Production leaves this null; tests inject an observer to race logout commits against in-flight commands.
/// </summary>
public interface IAppliedCommandReleaseObserver
{
    void BeforeEconomyCommitAndReplies(ZoneWorld world);
}