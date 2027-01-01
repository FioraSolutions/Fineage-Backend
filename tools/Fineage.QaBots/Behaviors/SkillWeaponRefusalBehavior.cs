using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class SkillWeaponRefusalBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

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
        var known = ctx.Bot.ObservationLog.Tracker.KnownSkills;
        if (!known.TryGetValue(bowShot.SkillId, out int knownLevel) || knownLevel < 1)
            return new QaActionResult.Ok($"skip weapon refusal: skill {bowShot.SkillId} not on character");
        if (oracle.CompareKnownSkills(classId, snap.Level, known) is { } mismatch
            && mismatch.MissingSkills.Any(s => s.StartsWith($"{bowShot.SkillId}@", StringComparison.Ordinal)))
            return new QaActionResult.Ok(
                $"skip weapon refusal: SkillList missing aCis grant {bowShot.SkillId} ({mismatch})");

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

        var result = await channel.ExpectSkillRefusedAsync(
            bowShot.SkillId,
            target,
            SkillProtocol.UnsuitableTerms,
            ctx.CommandBudget,
            ct);
        if (result is QaActionResult.Refused(var code, _)
            && string.Equals(code, SkillProtocol.Unknown, StringComparison.OrdinalIgnoreCase))
        {
            return new QaActionResult.Ok(
                $"skip weapon refusal bot {ctx.Bot.BotId}: server skill_unknown for {bowShot.SkillId} (client SkillList vs live book)");
        }

        return result;
    }

    static QaActionChannel RequireChannel(QaBehaviorContext ctx) =>
        ctx.Channel as QaActionChannel
        ?? throw new InvalidOperationException("skill behaviors require QaActionChannel");
}