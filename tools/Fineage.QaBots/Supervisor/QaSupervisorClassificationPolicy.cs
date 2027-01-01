namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorClassificationPolicy
{
    public static bool IsProvenOracleMismatch(QaSupervisorAnomalyRequest request) =>
        string.Equals(request.Trigger.Code, "oracle_mismatch", StringComparison.Ordinal) ||
        request.Oracle is not null;

    /// <summary>
    /// Merges offline and optional HTTP classifications. Oracle proofs always yield <c>server_bug</c>;
    /// AI-only <c>server_bug</c> is downgraded to <c>inconclusive</c>.
    /// </summary>
    public static string MergeClassification(
        string offlineClassification,
        string? httpClassification,
        bool oracleProven)
    {
        if (oracleProven)
            return "server_bug";

        if (string.Equals(offlineClassification, "server_bug", StringComparison.Ordinal))
            return "server_bug";

        if (httpClassification is null ||
            string.Equals(httpClassification, "inconclusive", StringComparison.Ordinal))
            return offlineClassification;

        if (string.Equals(httpClassification, "server_bug", StringComparison.Ordinal))
            return "inconclusive";

        return httpClassification;
    }

    /// <summary>Only oracle-proven <c>server_bug</c> may fail a QA run via supervisor opinion.</summary>
    public static bool ServerBugFailsRun(string mergedClassification, bool oracleProven) =>
        oracleProven && string.Equals(mergedClassification, "server_bug", StringComparison.Ordinal);

    public static int HttpCallPriority(QaSupervisorAnomalyRequest request)
    {
        if (IsProvenOracleMismatch(request))
            return int.MinValue;
        return request.Trigger.Code switch
        {
            "displacement_stall" or "death_burst" or "unexpected_reject_storm" => 0,
            _ => 1
        };
    }
}