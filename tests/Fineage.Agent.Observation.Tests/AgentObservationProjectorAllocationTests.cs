using Fineage.Agent.Contracts;
using Fineage.Zone.Observation;
using Xunit;

namespace Fineage.Agent.Observation.Tests;

/// <summary>
/// The projection runs off the tick but on the same shared heap, so its garbage is tick latency.
/// These pin the two mechanisms that used to make one projection allocate megabytes: the page-fit
/// search re-converting entities per attempt, and the payload check materialising the document.
/// </summary>
public sealed class AgentObservationProjectorAllocationTests
{
    static readonly CharacterId Character = new("4242");
    static readonly CorrelationId Correlation = new("corr-alloc");

    [Fact]
    public void Payload_measurement_does_not_materialise_the_document()
    {
        AgentObservation observation = Project(128);
        int expected = AgentContractJson.SerializeToUtf8(observation).Length;

        // Measuring must agree with the real encoding byte for byte.
        Assert.Equal(expected, AgentContractJson.MeasureUtf8(observation));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
            AgentContractJson.MeasureUtf8(observation);
        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 50;

        // The document is ~32 KB; the old measure allocated a byte[] that size on every check.
        Assert.True(perCall < expected / 4,
            $"MeasureUtf8 allocated {perCall} bytes per call for a {expected}-byte document");
    }

    [Fact]
    public void Paging_a_wide_scene_does_not_reconvert_entities_per_attempt()
    {
        // A scene wide enough that the byte cap forces the page below MaxEntities.
        ZoneObservationSnapshot snapshot = SnapshotFactory.Create(200, namePrefix: new string('N', 40));
        AgentObservation observation = Project(snapshot);
        Assert.True(observation.Entities.Count < AgentObservation.MaxEntities,
            "this scene must be shrunk by the payload cap, not the entity cap");

        // Warm the snapshot's derived cache so the measurement covers the steady state the agents see.
        Project(snapshot);

        long before = GC.GetAllocatedBytesForCurrentThread();
        const int iterations = 50;
        for (int i = 0; i < iterations; i++)
            Project(snapshot);
        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;

        // Every entity row is ~1.8 KB of contract objects. Re-converting the knownlist once per shrink
        // attempt cost megabytes; converting it once costs roughly one row per visible entity.
        long onePass = 200 * 1_800L;
        Assert.True(perCall < onePass,
            $"Project allocated {perCall} bytes, more than a single conversion pass ({onePass})");
    }

    static AgentObservation Project(int visible, string namePrefix = "Npc") =>
        Project(SnapshotFactory.Create(visible, namePrefix: namePrefix));

    static AgentObservation Project(ZoneObservationSnapshot snapshot)
    {
        AgentObservationResult result = AgentObservationProjector.Project(snapshot, Character, Correlation);
        Assert.True(result.Ok, result.Detail);
        return result.Observation!;
    }
}
