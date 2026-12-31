namespace Fineage.QaBots.Supervisor.LifeReview;

public readonly record struct QaLifeReviewInterval(TimeSpan Duration)
{
    public const string EnvironmentVariable = "FINEAGE_QA_LIFE_REVIEW_INTERVAL_SECONDS";
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(30);

    public static QaLifeReviewInterval ParseFromEnvironment()
    {
        string? raw = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw))
            return new QaLifeReviewInterval(DefaultDuration);
        return Parse(raw);
    }

    public static QaLifeReviewInterval Parse(string raw)
    {
        if (!int.TryParse(raw.Trim(), out int seconds))
        {
            throw new InvalidOperationException(
                $"invalid {EnvironmentVariable}='{raw}' — must be a positive integer number of seconds.");
        }

        if (seconds <= 0)
        {
            throw new InvalidOperationException(
                $"invalid {EnvironmentVariable}={seconds} — must be greater than zero.");
        }

        return new QaLifeReviewInterval(TimeSpan.FromSeconds(seconds));
    }
}