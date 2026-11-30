using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Protocol;
using Fineage.Zone.Olympiad;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public OlympiadBoard Olympiad => _olympiad.Board;

    /// <summary>
    /// Combat hook. <paramref name="winnerObjectId"/> 0 is a draw (the HP-less tie).
    /// A participant id is a decided win and grants the Noblesse Gate Pass.
    /// Packets from this call go out on the next simulation tick.
    /// </summary>
    public string? ReportOlympiadResult(int matchId, int winnerObjectId, DateTimeOffset? now = null)
    {
        var step = _olympiad.Board.Report(matchId, winnerObjectId, (now ?? WallNow()).ToUnixTimeMilliseconds());
        if (step.Error != null)
            return step.Error;
        ApplyOlympiad(step);
        return null;
    }

    public bool GrantNoblesse(int characterId)
    {
        return _olympiad.Board.GrantNoblesse(characterId);
    }

    public Task AdvanceOlympiadAsync(CancellationToken ct = default)
    {
        using (_affinity.Step())
            AtHookTick(tick =>
            {
                ApplyOlympiad(_olympiad.Step(tick));
                return 0;
            });
        return Task.CompletedTask;
    }

    public Task<string?> TryOlympiadStatusAsync(ZoneSession session, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        long now = NowUnixMs();
        var step = _olympiad.Advance(now);
        ApplyOlympiad(step);
        if (!step.RefreshAll && !step.RefreshStatus.Contains(session.ObjectId))
            QueueOlympiadStatus(session, now);

        return Task.FromResult<string?>(null);
    }

    /// <summary>Mobius <c>RequestWriteHeroWords</c> — claimed heroes only; persists on the olympiad board.</summary>
    public Task<string?> TryWriteHeroWordsAsync(ZoneSession session, string text, CancellationToken ct)
    {
        if (!IsLive(session) || !_byId.TryGetValue(session.ObjectId, out var player))
            return Task.FromResult<string?>("world");

        text ??= "";
        if (text.Length > OlympiadProtocol.HeroMessageMaxLength)
            return Task.FromResult<string?>("bad_request");

        if (!player.Hero || !_olympiad.Board.IsHero(player.ObjectId))
        {
            ZoneLog.Warn($"[olympiad] write hero words rejected non-hero characterId={player.ObjectId}");
            return Task.FromResult<string?>("forbidden");
        }

        if (!_olympiad.Board.SetHeroMessage(player.ObjectId, text))
        {
            ZoneLog.Warn($"[olympiad] write hero words missing hero row characterId={player.ObjectId}");
            return Task.FromResult<string?>("forbidden");
        }

        ZoneLog.Info($"olympiad hero words object={player.ObjectId} len={text.Length}");
        return Task.FromResult<string?>(null);
    }

    public Task<string?> TryOlympiadRegisterAsync(ZoneSession session, OlympiadRegisterRequestMsg request, CancellationToken ct)
    {
        if (request == null)
            return Task.FromResult<string?>("bad_request");
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        return RunOlympiadAsync(session, "register", now =>
        {
            var player = _byId[session.ObjectId];
            return _olympiad.Board.Register(ActorFor(player), request.Classed == 1, now);
        });
    }

    public Task<string?> TryOlympiadUnregisterAsync(ZoneSession session, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        return RunOlympiadAsync(session, "unregister", now => _olympiad.Board.Unregister(ActorFor(_byId[session.ObjectId]), now));
    }

    public Task<string?> TryOlympiadLeaveAsync(ZoneSession session, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        // Mobius RequestOlympiadObserverEnd: the same leave request ends an observation.
        if (_byId.TryGetValue(session.ObjectId, out var watcher) && EndOlympiadObserve(watcher))
            return Task.FromResult<string?>(null);
        return RunOlympiadAsync(session, "leave", now => _olympiad.Leave(session.ObjectId, now));
    }

    public Task<string?> TryAdminReportOlympiadAsync(
        ZoneSession session,
        int matchId,
        int winnerObjectId,
        CancellationToken ct,
        string source = AdminSourceInternal)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        // Rewards may SaveInventory → flush after the change (B8).
        string target = $"match:{matchId} winner:{winnerObjectId}";
        string before = AdminStateSnapshot(_byId.GetValueOrDefault(session.ObjectId));
        string? error = WithDeferredInventoryPersist(() =>
        {
            var step = _olympiad.Board.Report(matchId, winnerObjectId, NowUnixMs());
            if (step.Error == null)
                ApplyOlympiad(step);
            return step.Error;
        });
        string after = AdminStateSnapshot(_byId.GetValueOrDefault(session.ObjectId));
        AuditAdmin(session, _byId.GetValueOrDefault(session.ObjectId), "AdminReportOlympiadResult", target,
            before, after, source, error);
        return Task.FromResult(error);
    }

    void ApplyOlympiad(IReadOnlyList<OlympiadStep> steps)
    {
        foreach (var step in steps)
            ApplyOlympiad(step);
    }

    void NoteOlympiadDisconnect(ZoneEntity entity)
    {
        if (entity.Kind != ZoneEntityKind.Player)
            return;
        _olympiadArena.Remove(entity.ObjectId);
        _olympiadObservers.Remove(entity.ObjectId);
        var step = _olympiad.Disconnect(entity.ObjectId, NowUnixMs());
        ApplyOlympiad(step);
    }

    Task<string?> RunOlympiadAsync(Func<long, OlympiadStep> action)
    {
        string? error = WithDeferredInventoryPersist(() =>
        {
            long now = NowUnixMs();
            var step = action(now);
            ApplyOlympiad(step);
            return step.Error;
        });

        return Task.FromResult(error);
    }

    /// <summary>
    /// Runs one olympiad request and, when it was refused, records the refusal with the notice the player was shown.
    /// The board already emits the line; the journal adds the code so a refusal is searchable and a chain can assert it.
    /// </summary>
    Task<string?> RunOlympiadAsync(ZoneSession session, string action, Func<long, OlympiadStep> run)
    {
        OlympiadStep step = default!;
        string? error = WithDeferredInventoryPersist(() =>
        {
            long now = NowUnixMs();
            step = run(now);
            ApplyOlympiad(step);
            return step.Error;
        });

        if (error != null)
        {
            // The refusal line is the last notice: earlier notices on the step belong to the period catch-up.
            int lineId = step is { Notices.Count: > 0 } ? step.Notices[^1].MessageId : 0;
            string line = step is { Notices.Count: > 0 } ? step.Notices[^1].Text : "";
            RecordRefusal(session, "olympiad", action, error, lineId, line);
        }

        return Task.FromResult(error);
    }

    void ApplyOlympiad(OlympiadStep step)
    {
        long now = NowUnixMs();
        foreach (var notice in step.Notices)
            QueueNotice(notice);
        foreach (var move in step.Moves)
            QueueMove(move);
        foreach (var grant in step.Grants)
            QueueGrant(grant);
        foreach (var match in step.Matches)
            QueueMatch(match);
        foreach (var countdown in step.Countdowns)
            QueueCountdown(countdown);
        foreach (var result in step.Results)
            QueueResult(result);
        foreach (int id in step.RevokedHeroes)
            RevokeHero(id);

        if (step.RefreshAll)
        {
            foreach (var player in Players())
            {
                if (player.Session != null)
                    QueueOlympiadStatus(player.Session, now);
            }
        }
        else
        {
            foreach (int id in step.RefreshStatus)
            {
                if (_byId.TryGetValue(id, out var player) && player.Session != null)
                    QueueOlympiadStatus(player.Session, now);
            }
        }
    }

    void QueueMove(OlympiadMove move)
    {
        if (!_byId.TryGetValue(move.CharacterId, out var entity) || entity.Session == null)
            return;
        if (!move.Persist)
            EnterOlympiadArena(entity);
        else
            LeaveOlympiadArena(entity);
        int savedX = entity.X;
        int savedY = entity.Y;
        int savedZ = entity.Z;
        Relocate(entity, move.X, move.Y, move.Z, move.InstanceId, move.Persist);
        if (!move.Persist)
            SavePresence(entity.Session, savedX, savedY, savedZ, touchAccess: false);
    }

    void QueueGrant(OlympiadGrant grant)
    {
        if (!_byId.TryGetValue(grant.CharacterId, out var entity) || entity.Session == null || entity.Inventory == null)
            return;
        _ = _game.Items.Require(grant.ItemId);
        RecordBagChange(
            entity,
            LedgerTxKind.OlympiadGrant,
            LedgerAccount.Of(SystemAccount.Olympiad),
            () =>
            {
                var added = entity.Inventory.Add(grant.ItemId, grant.Count);
                var update = InventoryMessages.Update(InventoryChange.Add, added);
                // The Gate Pass lands in the bag, so Net clients need the same row the V2 frame carries.
                SaveInventory(entity.Session, entity.Inventory);
                return true;
            },
            _ => grant.ItemId);
    }

    void QueueNotice(OlympiadNotice notice)
    {
        var message = new SystemMessageMsg
        {
            Id = notice.MessageId,
            Params = notice.Params,
            Text = notice.Text
        };
        if (notice.CharacterId == 0)
        {
            var live = new List<int>();
            foreach (var player in Players())
            {
                if (player.Session != null)
                {
                    live.Add(player.ObjectId);
                }
            }
            if (live.Count > 0)
                NetBridge?.FanoutSystemMessage(live, message);
            return;
        }

        if (_byId.TryGetValue(notice.CharacterId, out var target) && target.Session != null)
        {
            NetBridge?.FanoutSystemMessage([target.ObjectId], message);
        }
    }

}
