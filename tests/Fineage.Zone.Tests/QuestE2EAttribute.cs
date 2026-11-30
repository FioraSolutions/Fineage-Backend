using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Marks a zone test class as end-to-end coverage of the listed Mobius quest ids: the character enters a live
/// world, talks / kills over the Net path, and the test asserts the packets, the journal and whatever the script
/// grants. This is strictly stronger than a golden scenario (which replays the quest machine alone) and strictly
/// weaker than a full retail playthrough (the world is a bench, not a client), so it is counted separately.
///
/// <c>tools/quest_status.py</c> reads this attribute out of the test sources to produce the <c>e2e-covered</c>
/// counter, which is why the ids live here and not in a document: adding a chain means annotating its test, and
/// the counter cannot drift from what CI actually runs.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class QuestE2EAttribute : Attribute
{
    public QuestE2EAttribute(params int[] questIds) => QuestIds = questIds;

    public IReadOnlyList<int> QuestIds { get; }
}
