namespace Fineage.Security.Behavior;

sealed class BehavioralCharacterState
{
    readonly int _characterObjectId;
    readonly BehavioralEventRingBuffer _events = new(BehavioralEventSchema.MaxEventsPerCharacter);
    long _sessionEnteredMs;
    long _lastScoreReportMs;
    int _lastReportedScore;

    public BehavioralCharacterState(int characterObjectId) => _characterObjectId = characterObjectId;

    public void Apply(BehavioralGameplayEvent ev)
    {
        if (ev.Kind == BehavioralGameplayEventKind.SessionEnter)
            _sessionEnteredMs = ev.UnixMilliseconds;

        if (ev.Kind is BehavioralGameplayEventKind.MoveStart or BehavioralGameplayEventKind.AttackIntent
            or BehavioralGameplayEventKind.SessionEnter)
            _events.Add(ev);
    }

    public bool TryScore(long nowUnixMs, out BehavioralRiskObservation? observation)
    {
        observation = null;
        if (_events.Count < BehavioralRiskScorer.MinimumActionSamples)
            return false;

        BehavioralFeatureSnapshot features = BehavioralFeatureExtractor.Extract(_events, nowUnixMs, _sessionEnteredMs);
        BehavioralRiskScore score = BehavioralRiskScorer.Score(in features);
        if (score.Total < BehavioralRiskScorer.ElevatedScoreThreshold)
            return false;

        if (nowUnixMs - _lastScoreReportMs < BehavioralRiskScorer.ReportCooldownMilliseconds
            && score.Total <= _lastReportedScore)
            return false;

        _lastScoreReportMs = nowUnixMs;
        _lastReportedScore = score.Total;
        observation = new BehavioralRiskObservation(
            _characterObjectId,
            score.ScoreVersion,
            BehavioralFeatureExtractor.FeatureVersion,
            BehavioralEventSchema.CurrentVersion,
            nowUnixMs,
            score.Total,
            score.Confidence,
            score.Evidence,
            features);
        return true;
    }
}