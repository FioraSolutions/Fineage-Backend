using Fineage.Net.Contract;
using Fineage.Protocol;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    public async Task<QaActionResult> PartyInviteAsync(int targetObjectId, TimeSpan budget, CancellationToken ct)
    {
        TrackPending("party_invite", budget, $"target={targetObjectId}");
        try
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
            var retryDelay = TimeSpan.FromMilliseconds(250);
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                int afterFrames = _bot.ObservationLog.FrameCount;
                await _bot.SendTrackedZoneAsync(
                    NetOpcode.PartyInviteRequest,
                    NetCodec.EncodePartyInviteRequest(new PartyInviteRequestNetMsg { TargetObjectId = targetObjectId }),
                    ct,
                    targetObjectId);
                await Task.Delay(120, ct);
                if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                {
                    if (reject == "party_waiting"
                        && DateTimeOffset.UtcNow + TimeSpan.FromSeconds(RequestProtocol.TimeoutSeconds + 1) < deadline)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(RequestProtocol.TimeoutSeconds + 1), ct);
                        continue;
                    }

                    if (reject == "party_busy" && DateTimeOffset.UtcNow + retryDelay < deadline)
                    {
                        await Task.Delay(retryDelay, ct);
                        continue;
                    }

                    return new QaActionResult.Refused(reject ?? "reject", "party invite rejected");
                }

                return new QaActionResult.Ok("party invite sent");
            }

            return new QaActionResult.Timeout("party invite still refused after retries");
        }
        finally
        {
            DropPending("party_invite");
        }
    }

    public async Task<QaPartyAsk?> WaitPartyAskAsync(
        int expectedInviterObjectId,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        int frames = _bot.ObservationLog.FrameCount;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var frame in _bot.ObservationLog.Snapshot())
            {
                if (frame.Opcode != NetOpcode.PartyAskJoin)
                    continue;
                var ask = NetCodec.DecodePartyAskJoin(frame.Payload);
                if (expectedInviterObjectId > 0 && ask.RequestorObjectId != expectedInviterObjectId)
                    continue;
                return new QaPartyAsk(ask.RequestorObjectId);
            }

            await Task.Delay(100, ct);
        }

        return null;
    }

    public async Task<QaActionResult> PartyAnswerAsync(int requestorObjectId, int response, TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset answeredAt = DateTimeOffset.UtcNow;
        int afterFrames = _bot.ObservationLog.FrameCount;
        TrackPending("party_answer", budget, $"requestor={requestorObjectId} response={response}");
        try
        {
            await _bot.SendTrackedZoneAsync(
                NetOpcode.PartyAnswerJoinRequest,
                NetCodec.EncodePartyAnswerJoinRequest(new PartyAnswerJoinRequestNetMsg
                {
                    RequestorObjectId = requestorObjectId,
                    Response = response
                }),
                ct,
                requestorObjectId);

            DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (response == 1 && _bot.ObservationLog.ContainsOpcodeAfter(afterFrames, NetOpcode.PartyMemberList))
                    return new QaActionResult.Ok("joined party");
                if (response == 0)
                {
                    // JoinResult is fanout to the requestor only; invitee waits for the answer round-trip so the
                    // inviter's pending request is cleared before the next party_invite step (avoids party_waiting).
                    if (DateTimeOffset.UtcNow >= answeredAt + TimeSpan.FromSeconds(1))
                        return new QaActionResult.Ok("declined party invite");
                }

                if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                    return new QaActionResult.Refused(reject ?? "reject", "party answer rejected");
                await Task.Delay(80, ct);
            }

            return new QaActionResult.Timeout("no party join result after answer");
        }
        finally
        {
            DropPending("party_answer");
        }
    }

    public async Task<QaActionResult> PartyLeaveAsync(TimeSpan budget, CancellationToken ct)
    {
        int framesBefore = _bot.ObservationLog.FrameCount;
        TrackPending("party_leave", budget, "leave");
        try
        {
            await _bot.SendTrackedZoneAsync(
                NetOpcode.PartyLeaveRequest,
                NetCodec.EncodePartyLeaveRequest(),
                ct);
            DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (QaFrameScan.TryPartyMemberListMemberCount(_bot, framesBefore, out int count) && count == 0)
                    return new QaActionResult.Ok("left party");
                if (_bot.ObservationLog.ContainsRejectAfter(framesBefore, out string? reject))
                    return new QaActionResult.Refused(reject ?? "reject", "party leave rejected");
                await Task.Delay(80, ct);
            }

            return new QaActionResult.Timeout("party leave not confirmed");
        }
        finally
        {
            DropPending("party_leave");
        }
    }

    public async Task<QaActionResult> ClanCreateAsync(string clanName, TimeSpan budget, CancellationToken ct)
    {
        int afterFrames = _bot.ObservationLog.FrameCount;
        TrackPending("clan_create", budget, clanName);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.ClanCreateRequest,
            NetCodec.EncodeClanCreateRequest(new ClanCreateRequestNetMsg { Name = clanName }),
            ct);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var snap = QaWorldProjector.Project(_bot);
            if (snap.ClanId is > 0)
                return new QaActionResult.Ok($"clan created id={snap.ClanId}");
            int frameIdx = 0;
            foreach (var frame in _bot.ObservationLog.Snapshot())
            {
                frameIdx++;
                if (frameIdx <= afterFrames)
                    continue;
                if (frame.Opcode == NetOpcode.PledgeStatus)
                {
                    var pledge = NetCodec.DecodePledgeStatus(frame.Payload);
                    if (pledge.ClanId > 0)
                        return new QaActionResult.Ok($"clan created id={pledge.ClanId}");
                }
                else if (frame.Opcode == NetOpcode.PledgeMemberList)
                {
                    var roster = NetCodec.DecodePledgeMemberList(frame.Payload);
                    if (roster.ClanId > 0)
                        return new QaActionResult.Ok($"clan created id={roster.ClanId}");
                }
            }

            if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", $"clan create rejected ({clanName})");
            await Task.Delay(80, ct);
        }

        return new QaActionResult.Timeout("clan create did not appear on UserInfo");
    }

    public async Task<QaActionResult> ClanInviteAsync(int targetObjectId, TimeSpan budget, CancellationToken ct)
    {
        int afterFrames = _bot.ObservationLog.FrameCount;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.ClanInviteRequest,
            NetCodec.EncodeClanInviteRequest(new ClanInviteRequestNetMsg { TargetObjectId = targetObjectId }),
            ct,
            targetObjectId);
        await Task.Delay(80, ct);
        if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
            return new QaActionResult.Refused(reject ?? "reject", "clan invite rejected");
        return new QaActionResult.Ok("clan invite sent");
    }

    public async Task<QaActionResult> ClanAnswerAsync(int requestorObjectId, int response, TimeSpan budget, CancellationToken ct)
    {
        int afterFrames = _bot.ObservationLog.FrameCount;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.ClanAnswerJoinRequest,
            NetCodec.EncodeClanAnswer(new ClanAnswerNetMsg
            {
                RequestorObjectId = requestorObjectId,
                Response = response
            }),
            ct,
            requestorObjectId);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var snap = QaWorldProjector.Project(_bot);
            if (response == 1 && snap.ClanId is > 0)
                return new QaActionResult.Ok("joined clan");
            if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", "clan answer rejected");
            await Task.Delay(80, ct);
        }

        return new QaActionResult.Timeout("clan join not confirmed");
    }

    public async Task<QaActionResult> ClanLeaveAsync(TimeSpan budget, CancellationToken ct)
    {
        int afterFrames = _bot.ObservationLog.FrameCount;
        int clanBefore = QaWorldProjector.Project(_bot).ClanId ?? 0;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.ClanLeaveRequest,
            Array.Empty<byte>(),
            ct);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var snap = QaWorldProjector.Project(_bot);
            if (clanBefore > 0 && (snap.ClanId ?? 0) == 0)
                return new QaActionResult.Ok("left clan");
            int frameIdx = 0;
            foreach (var frame in _bot.ObservationLog.Snapshot())
            {
                frameIdx++;
                if (frameIdx <= afterFrames)
                    continue;
                if (frame.Opcode == NetOpcode.PledgeStatus)
                {
                    var pledge = NetCodec.DecodePledgeStatus(frame.Payload);
                    if (pledge.ClanId == 0)
                        return new QaActionResult.Ok("left clan");
                }
            }

            if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", "clan leave rejected");
            await Task.Delay(80, ct);
        }

        return new QaActionResult.Timeout("clan leave not confirmed");
    }

    public async Task<QaActionResult> ClanDissolveAsync(TimeSpan budget, CancellationToken ct)
    {
        int afterFrames = _bot.ObservationLog.FrameCount;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.ClanDissolveRequest,
            Array.Empty<byte>(),
            ct);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.ObservationLog.ContainsRejectAfter(afterFrames, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", "clan dissolve rejected");
            await Task.Delay(200, ct);
        }

        return new QaActionResult.Ok("clan dissolve requested");
    }
}

public sealed record QaPartyAsk(int RequestorObjectId);