namespace Fineage.Game.AntiBot;

/// <summary>
/// In-process telemetry collector: O(1) ring-buffer writes, no I/O on the simulation thread.
/// </summary>
public sealed class BotSuspicionTelemetryHub
{
    readonly Dictionary<int, BotSuspicionCharacterTelemetry> _characters = new();
    readonly BotSuspicionMobSpawnIndex _mobSpawns = new();
    readonly BotSuspicionSyncTracker _sync = new();

    public int TrackedCharacterCount => _characters.Count;

    public void OnSessionEnter(in BotSuspicionSessionContext ctx, long unixMs)
    {
        if (ctx.CharacterObjectId <= 0)
            return;

        if (!_characters.TryGetValue(ctx.CharacterObjectId, out BotSuspicionCharacterTelemetry? state))
        {
            state = new BotSuspicionCharacterTelemetry(
                ctx.CharacterObjectId,
                ctx.Account,
                ctx.ClientIpKey,
                ctx.ClientSubnetKey);
            _characters[ctx.CharacterObjectId] = state;
        }

        state.OnSessionEnter(unixMs);
    }

    public void OnSessionLeave(int characterObjectId) => _characters.Remove(characterObjectId);

    public void RecordMobSpawned(int objectId, long unixMs) => _mobSpawns.RecordSpawn(objectId, unixMs);

    public void RecordMobDespawned(int objectId) => _mobSpawns.Remove(objectId);

    /// <summary>Lightweight session heartbeat; advances marathon segment without recording a combat action.</summary>
    public void SessionPulse(int characterObjectId, long unixMs)
    {
        if (!_characters.TryGetValue(characterObjectId, out _))
            return;
    }

    public void RecordMove(in BotSuspicionSessionContext ctx, int x, int y, long unixMs)
    {
        if (!TryGetOrCreate(ctx, out BotSuspicionCharacterTelemetry? state))
            return;
        state.NoteMove(x, y, unixMs);
    }

    public void RecordAction(
        in BotSuspicionSessionContext ctx,
        BotSuspicionActionKind kind,
        long unixMs,
        int targetObjectId = 0)
    {
        if (!TryGetOrCreate(ctx, out BotSuspicionCharacterTelemetry? state))
            return;

        if (kind is BotSuspicionActionKind.Attack or BotSuspicionActionKind.Skill or BotSuspicionActionKind.Loot)
            state.NoteCombatAction(unixMs);
        else if (kind == BotSuspicionActionKind.Move)
            return;

        if (kind is BotSuspicionActionKind.Attack or BotSuspicionActionKind.Skill
            && targetObjectId > 0
            && _mobSpawns.TryGetSpawnUnixMs(targetObjectId, out long spawnMs))
        {
            long delta = unixMs - spawnMs;
            if (delta is >= 0 and < BotSuspicionScorer.InstantReactionThresholdMilliseconds)
                state.InstantSpawnReactionHits++;
        }

        _sync.Record(ctx.ClientSubnetKey, ctx.Account, kind, unixMs);
        int syncedAccounts = _sync.CountSyncedAccounts(ctx.ClientSubnetKey, kind, unixMs);
        if (syncedAccounts >= BotSuspicionScorer.MultiboxMinAccounts)
        {
            foreach (BotSuspicionCharacterTelemetry tracked in _characters.Values)
            {
                if (!string.Equals(tracked.ClientSubnetKey, ctx.ClientSubnetKey, StringComparison.Ordinal))
                    continue;
                tracked.MultiboxSyncHits++;
            }
        }
    }

    public BotSuspicionScore ScoreCharacter(int characterObjectId, long nowUnixMs) =>
        _characters.TryGetValue(characterObjectId, out BotSuspicionCharacterTelemetry? state)
            ? BotSuspicionScorer.Score(state, nowUnixMs)
            : BotSuspicionScore.None;

    public IReadOnlyList<BotSuspicionSnapshot> GetFlaggedSnapshots(int minScore, int limit, long nowUnixMs) =>
        BotSuspicionScorer.GetFlaggedSnapshots(_characters, minScore, limit, nowUnixMs);

    public bool TryGetSessionStats(int characterObjectId, long nowUnixMs, out BotSuspicionSessionStats stats)
    {
        if (!_characters.TryGetValue(characterObjectId, out BotSuspicionCharacterTelemetry? state))
        {
            stats = null!;
            return false;
        }

        var times = new List<long>(BotSuspicionCharacterTelemetry.ActionTimestampCapacity);
        state.CopyActionTimes(times);
        stats = new BotSuspicionSessionStats(
            times.Count,
            state.ContinuousActiveMilliseconds(nowUnixMs),
            state.InstantSpawnReactionHits,
            state.MultiboxSyncHits);
        return true;
    }

    bool TryGetOrCreate(in BotSuspicionSessionContext ctx, out BotSuspicionCharacterTelemetry state)
    {
        if (ctx.CharacterObjectId <= 0)
        {
            state = null!;
            return false;
        }

        if (!_characters.TryGetValue(ctx.CharacterObjectId, out state!))
        {
            state = new BotSuspicionCharacterTelemetry(
                ctx.CharacterObjectId,
                ctx.Account,
                ctx.ClientIpKey,
                ctx.ClientSubnetKey);
            _characters[ctx.CharacterObjectId] = state;
        }

        return true;
    }
}