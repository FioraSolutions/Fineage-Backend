using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class SkillRotationBehavior : IQaBehavior
{
    public string Name => "skill_rotation";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        int classId = ctx.Bot.Scenario.ClassId;
        var snap = await ctx.Channel.ObserveAsync(ct);
        AcisSkillDefinition skill = ctx.CurrentStep?.SkillId is int stepSkill
            ? oracle.GrantsAtLevel(classId, snap.Level)
                .Where(g => g.SkillId == stepSkill)
                .Select(g => new AcisSkillXmlIndex(AcisClassSkillOracle.FindRepoRoot()).Load(g.SkillId, g.SkillLevel))
                .FirstOrDefault() ?? oracle.PickQaActiveSkill(classId, snap.Level)
            : oracle.PickQaActiveSkill(classId, snap.Level);

        if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId,
                FightNpcBehavior.MeleePickRange,
                out int target))
        {
            return new QaActionResult.Timeout("no attack target in range for skill verification");
        }

        return await RequireChannel(ctx).VerifyActiveSkillAsync(
            skill,
            target,
            ctx.CommandBudget,
            ct);
    }

    static QaActionChannel RequireChannel(QaBehaviorContext ctx) =>
        ctx.Channel as QaActionChannel
        ?? throw new InvalidOperationException("skill behaviors require QaActionChannel");
}