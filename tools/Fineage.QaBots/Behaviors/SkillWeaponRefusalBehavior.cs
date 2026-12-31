using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class SkillWeaponRefusalBehavior : IQaBehavior
{
    public string Name => "skill_weapon_refusal";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        ctx.Ledger.Note(QaInventoryChangeCause.Loot, "weapon refusal follow-up (post-rotation combat state)");
        ctx.AllowedRejectCodes.Add(SkillProtocol.UnsuitableTerms);
        ctx.AllowedRejectCodes.Add("skill_unsuitable_terms");
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        int classId = ctx.BotClassId;
        var snap = await ctx.Channel.ObserveAsync(ct);
        if (!oracle.TryWeaponRefusalSkill(classId, snap.Level, out var bowShot))
            return new QaActionResult.Ok($"skip weapon refusal: class {classId} has no aCis bow skill at L{snap.Level}");
        if (!ctx.Bot.ObservationLog.Tracker.KnownSkills.ContainsKey(bowShot.SkillId))
            return new QaActionResult.Ok($"skip weapon refusal: skill {bowShot.SkillId} not on character");

        if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                ctx.Scenario.FightNpcTemplateId,
                FightNpcBehavior.MeleePickRange,
                out int target))
            target = ctx.Bot.SelfObjectId;

        var channel = RequireChannel(ctx);
        // Interlude queues the UseSkill while casting; refusal is observed only after the cast window (Mobius parity).
        await channel.WaitForPriorSkillCastIdleAsync(
            TimeSpan.FromSeconds(4.5),
            TimeSpan.FromSeconds(Math.Min(30, ctx.CommandBudget.TotalSeconds)),
            ct);

        return await channel.ExpectSkillRefusedAsync(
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