using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public sealed class VitalsAndPositionInvariant : IQaInvariant
{
    public const int MinSanityZ = -20000;
    public const int MaxSanityZ = 10000;

    private const string InvariantName = "VitalsAndPositionInvariant";

    public string Name => InvariantName;

    public IEnumerable<QaInvariantFinding> Check(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        if (!snapshot.HasFinitePosition)
        {
            yield return Finding(ctx, "invalid_position", "non-finite coordinates", stuck: true, now);
            yield break;
        }

        if (snapshot.Z < MinSanityZ || snapshot.Z > MaxSanityZ)
            yield return Finding(ctx, "z_out_of_range", $"z={snapshot.Z}", stuck: true, now);

        if (snapshot.CurHp < 0 || snapshot.MaxHp > 0 && snapshot.CurHp > snapshot.MaxHp)
            yield return Finding(ctx, "hp_out_of_range", $"hp={snapshot.CurHp}/{snapshot.MaxHp}", stuck: false, now);

        if (snapshot.CurMp < 0 || snapshot.MaxMp > 0 && snapshot.CurMp > snapshot.MaxMp)
            yield return Finding(ctx, "mp_out_of_range", $"mp={snapshot.CurMp}/{snapshot.MaxMp}", stuck: false, now);
    }

    static QaInvariantFinding Finding(QaBehaviorContext ctx, string code, string summary, bool stuck, DateTimeOffset at) =>
        new(InvariantName, code, summary, ctx.Bot.BotId, ctx.CurrentStepId, ctx.CurrentQuestIdForReport, stuck, at);
}