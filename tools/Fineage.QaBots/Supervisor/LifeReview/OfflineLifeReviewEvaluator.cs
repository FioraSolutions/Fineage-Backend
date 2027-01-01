namespace Fineage.QaBots.Supervisor.LifeReview;

/// <summary>
/// Deterministic life-review verdicts (always used — never sent over HTTP even when anomaly supervisor is HTTP).
/// </summary>
public static class OfflineLifeReviewEvaluator
{
    public static QaLifeReviewResponse Evaluate(QaLifeReviewRequest request)
    {
        QaLifeReviewDigest d = request.Digest;

        if (!string.IsNullOrEmpty(d.CatalogError))
        {
            return Suspicious(
                "catalog_error",
                $"Hunting ground catalog reference is broken: {d.CatalogError}");
        }

        if (d.HuntExpected && !d.IncompleteWindow && d.HuntActiveSeconds >= TimeSpan.FromMinutes(5) &&
            d.NetExpDelta <= 0 && d.IdleOrStuckSeconds < TimeSpan.FromMinutes(2))
        {
            return Suspicious(
                "zero_xp_while_hunting",
                "Hunting behaviors ran for several minutes with no net XP gain.");
        }

        if (!d.IncompleteWindow && d.HuntExpected && d.IdleOrStuckSeconds >= TimeSpan.FromMinutes(10))
        {
            return Suspicious(
                "excessive_idle_stuck",
                $"Idle/stuck time {d.IdleOrStuckSeconds.TotalMinutes:0} min during a complete review window.");
        }

        if (d.LevelUps > 0 && d.NetExpDelta < 0 && d.Deaths == 0)
        {
            return Suspicious(
                "xp_accounting",
                "Level increased but net XP delta is negative without recorded deaths.");
        }

        return new QaLifeReviewResponse
        {
            Verdict = "no_issue_found",
            Summary = "Offline life review: no suspicious pattern detected.",
            Suspicious = false
        };
    }

    static QaLifeReviewResponse Suspicious(string verdict, string summary) =>
        new()
        {
            Verdict = verdict,
            Summary = summary,
            Suspicious = true
        };
}