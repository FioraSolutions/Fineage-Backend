namespace Fineage.QaBots.Tests.Supervisor;

public sealed class FakeTimeProvider : TimeProvider
{
    DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset? start = null) =>
        _utcNow = start ?? DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow += delta;
}