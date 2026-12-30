using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class SkillWeaponRefusalBehavior : IQaBehavior
{
    public string Name => "skill_weapon_refusal";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        ctx.AllowedRejectCodes.Add(SkillProtocol.UnsuitableTerms);
        ctx.AllowedRejectCodes.Add("skill_unsuitable_terms");
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        int classId = ctx.Bot.Scenario.ClassId;
        var snap = await ctx.Channel.ObserveAsync(ct);
        var bowShot = oracle.WeaponRefusalSkill(classId, snap.Level);

        if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                ctx.Scenario.FightNpcTemplateId,
                FightNpcBehavior.MeleePickRange,
                out int target))
            target = ctx.Bot.SelfObjectId;

        return await RequireChannel(ctx).ExpectSkillRefusedAsync(
            bowShot.SkillId,
            target,
            SkillProtocol.UnsuitableTerms,
            ctx.CommandBudget,
            ct);
    }

    static QaActionChannel RequireChannel(QaBehaviorContext ctx) =>
        ctx.Channel as QaActionChannel
        ?? throw new InvalidOperationException("skill behaviors require QaActionChannel");
}