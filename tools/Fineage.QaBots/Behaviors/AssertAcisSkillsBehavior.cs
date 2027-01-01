using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>
/// Compares Fineage <c>SkillList</c> against aCis class XML grants; fails fast on mismatch.
/// </summary>
public sealed class AssertAcisSkillsBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "assert_acis_skills";

    public Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        int classId = ctx.BotClassId;
        int level = ctx.Bot.ObservationLog.Tracker.SelfLevel;
        var observed = ctx.Bot.ObservationLog.Tracker.KnownSkills;
        var mismatch = oracle.CompareKnownSkills(classId, level, observed);
        if (mismatch is null)
            return Task.FromResult<QaActionResult>(new QaActionResult.Ok("skill list matches aCis grants"));
        return Task.FromResult<QaActionResult>(
            new QaActionResult.Refused("acis_skill_mismatch", mismatch.ToString()));
    }
}