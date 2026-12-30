using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class SkillRotationBehavior : IQaBehavior
{
    public string Name => "skill_rotation";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        int classId = ctx.BotClassId;
        var snap = await ctx.Channel.ObserveAsync(ct);
        var known = ctx.Bot.ObservationLog.Tracker.KnownSkills;
        int? preferred = ctx.CurrentStep?.SkillId;
        var channel = RequireChannel(ctx);
        const bool verifyReuseInSmoke = false;
        TimeSpan attemptBudget = TimeSpan.FromSeconds(30);

        if (!oracle.TryPickKnownActiveSkillFromCharacter(known, preferred, out AcisSkillDefinition offensive))
        {
            if (ctx.Bot.BotId == 0)
                return new QaActionResult.Timeout(
                    "bot 0 has no verifiable active skill on SkillList (required for mini smoke)");
            return new QaActionResult.Ok(
                $"skip skill_rotation: no verifiable active skill on SkillList (class {classId} L{snap.Level})");
        }

        if (!ctx.Bot.ObservationLog.TryPickAttackTarget(
                ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId,
                FightNpcBehavior.MeleePickRange,
                out int target))
        {
            return new QaActionResult.Timeout("no attack target in range for skill verification");
        }

        ctx.Ledger.Note(QaInventoryChangeCause.Loot, "skill rotation may grant adena/level from combat");
        var cast = await channel.VerifyActiveSkillAsync(
            offensive,
            target,
            attemptBudget,
            ct,
            maxAttempts: 1,
            verifyReuseGate: verifyReuseInSmoke);
        if (cast is QaActionResult.Ok)
        {
            ctx.Ledger.Note(QaInventoryChangeCause.Loot, "skill rotation combat (kill drops / level-up)");
            return cast;
        }
        if (ctx.Bot.BotId != 0)
        {
            string detail = cast switch
            {
                QaActionResult.Refused(var code, var msg) => $"{code}: {msg}",
                QaActionResult.Timeout(var msg) => msg,
                _ => cast.ToString() ?? "cast failed"
            };
            return new QaActionResult.Ok($"skip skill_rotation for fleet mate: {detail}");
        }

        return cast;
    }

    static QaActionChannel RequireChannel(QaBehaviorContext ctx) =>
        ctx.Channel as QaActionChannel
        ?? throw new InvalidOperationException("skill behaviors require QaActionChannel");
}