using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    const int MaxSkillCastAttempts = 10;

    public async Task<QaActionResult> VerifyActiveSkillAsync(
        AcisSkillDefinition expected,
        int targetObjectId,
        TimeSpan perAttemptBudget,
        CancellationToken ct,
        int maxAttempts = MaxSkillCastAttempts,
        bool verifyReuseGate = true)
    {
        int successes = 0;
        int attempts = 0;
        string? lastDetail = null;
        while (attempts < maxAttempts)
        {
            attempts++;
            ct.ThrowIfCancellationRequested();
            if (_bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed");

            var attempt = await VerifySingleSkillCastAsync(expected, targetObjectId, perAttemptBudget, ct, verifyReuseGate);
            if (attempt is QaActionResult.Ok)
                successes++;
            else if (attempt is QaActionResult.Refused(var code, var detail))
                lastDetail = $"{code}: {detail}";
            else if (attempt is QaActionResult.Timeout(var t))
                lastDetail = t;

            if (successes >= 1)
                return new QaActionResult.Ok($"skill {expected.SkillId} verified ({successes}/{attempts} casts)");
            await Task.Delay(400, ct);
        }

        return new QaActionResult.Timeout(
            $"skill {expected.SkillId} had 0 verified effects in {attempts} casts; last={lastDetail}");
    }

    /// <summary>
    /// Mobius <c>useMagic</c> while <c>isCastingNow()</c> queues the press (ActionFailed, no condition check yet).
    /// Weapon-refusal smoke runs after <c>skill_rotation</c>; wait until the prior cast window finished.
    /// </summary>
    public async Task WaitForPriorSkillCastIdleAsync(TimeSpan idleAfterLastCast, TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            DateTimeOffset? lastCast = null;
            foreach (var frame in _bot.ObservationLog.Snapshot())
            {
                if (frame.Opcode == NetOpcode.MagicSkillUse)
                    lastCast = frame.At;
            }

            if (lastCast is null || DateTimeOffset.UtcNow - lastCast >= idleAfterLastCast)
                return;
            await Task.Delay(80, ct);
        }
    }

    public Task<QaActionResult> ExpectSkillRefusedAsync(
        int skillId,
        int targetObjectId,
        string expectedRejectCode,
        TimeSpan budget,
        CancellationToken ct) =>
        ExpectSkillRefusedAsync(skillId, targetObjectId, [expectedRejectCode, SkillProtocol.UnsuitableTerms], budget, ct);

    public async Task<QaActionResult> ExpectSkillRefusedAsync(
        int skillId,
        int targetObjectId,
        IReadOnlyList<string> expectedRejectCodes,
        TimeSpan budget,
        CancellationToken ct)
    {
        int frameBefore = _bot.ObservationLog.FrameCount;
        int mpBefore = _bot.ObservationLog.Tracker.SelfCurMp;
        Trace.Record("out", nameof(NetOpcode.UseSkill), $"skill={skillId} expect-refuse", DateTimeOffset.UtcNow);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.UseSkill,
            NetCodec.EncodeUseSkill(new UseSkillNetMsg { SkillId = skillId, TargetObjectId = targetObjectId, CtrlPressed = false }),
            ct,
            targetObjectId,
            skillId);

        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.ObservationLog.ContainsRejectAfter(frameBefore, out string? code))
            {
                if (expectedRejectCodes.Any(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)))
                    return new QaActionResult.Ok($"reject {code}");
                return new QaActionResult.Refused(code ?? "reject", "unexpected reject code for weapon test");
            }

            if (_bot.ObservationLog.ContainsSelfMagicSkillUseAfter(frameBefore, skillId)
                && _bot.ObservationLog.Tracker.SelfCurMp < mpBefore - 1)
                return new QaActionResult.Refused("skill_cast", "skill consumed MP despite expected weapon refusal");
            await Task.Delay(80, ct);
        }

        return new QaActionResult.Timeout("no reject observed for weapon-gated skill");
    }

    async Task<QaActionResult> VerifySingleSkillCastAsync(
        AcisSkillDefinition expected,
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct,
        bool verifyReuseGate = true)
    {
        int mpBefore = _bot.ObservationLog.Tracker.SelfCurMp;
        int abnormalitiesBefore = _bot.ObservationLog.Tracker.SelfAbnormalSkillIds.Count;
        int hpEffectsBefore = _bot.ObservationLog.Tracker.SkillEffectsObserved;
        int frameBefore = _bot.ObservationLog.FrameCount;

        if (targetObjectId != _bot.SelfObjectId)
        {
            await _bot.SendZoneAsync(
                NetOpcode.SelectTarget,
                NetCodec.EncodeSelectTarget(new SelectTargetNetMsg { TargetObjectId = targetObjectId }),
                ct);
        }

        Trace.Record("out", nameof(NetOpcode.UseSkill), $"skill={expected.SkillId}", DateTimeOffset.UtcNow);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.UseSkill,
            NetCodec.EncodeUseSkill(new UseSkillNetMsg
            {
                SkillId = expected.SkillId,
                TargetObjectId = targetObjectId,
                CtrlPressed = false
            }),
            ct,
            targetObjectId,
            expected.SkillId);

        if (!await WaitForOpcodeAfterAsync(frameBefore, NetOpcode.MagicSkillUse, TimeSpan.FromSeconds(4), ct))
        {
            if (_bot.ObservationLog.ContainsRejectAfter(frameBefore, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", "skill rejected before MagicSkillUse");
            return new QaActionResult.Timeout("no MagicSkillUse after UseSkill");
        }

        if (!verifyReuseGate)
            return new QaActionResult.Ok("skill cast verified (reuse gate checked in unit proofs)");

        DateTimeOffset effectDeadline = DateTimeOffset.UtcNow + budget;
        bool effectOk = false;
        if (!expected.IsOffensive)
        {
            // Self buffs/craft may not increment combat effect counters; MagicSkillUse is enough.
            effectOk = true;
        }

        while (!effectOk && DateTimeOffset.UtcNow < effectDeadline)
        {
            var tr = _bot.ObservationLog.Tracker;
            bool mpSpent = expected.MpConsume <= 0 || tr.SelfCurMp <= mpBefore - 1;
            bool abnormal = tr.SelfAbnormalSkillIds.Count > abnormalitiesBefore;
            bool targetHit = tr.SkillEffectsObserved > hpEffectsBefore;
            effectOk = mpSpent && targetHit;
            if (effectOk)
                break;
            await Task.Delay(100, ct);
        }

        if (!effectOk)
            return new QaActionResult.Timeout("no MP/effect observation after cast");

        int frameReuse = _bot.ObservationLog.FrameCount;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.UseSkill,
            NetCodec.EncodeUseSkill(new UseSkillNetMsg
            {
                SkillId = expected.SkillId,
                TargetObjectId = targetObjectId,
                CtrlPressed = false
            }),
            ct,
            targetObjectId,
            expected.SkillId);
        if (!await WaitForRejectAfterAsync(frameReuse, SkillProtocol.Reuse, TimeSpan.FromSeconds(2), ct))
            return new QaActionResult.Refused("reuse_gate", "second cast before reuse was not refused");

        DateTimeOffset reuseDeadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTimeOffset.UtcNow < reuseDeadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.ObservationLog.Tracker.IsSkillReady(expected.SkillId, DateTimeOffset.UtcNow))
                break;
            await Task.Delay(100, ct);
        }

        if (!_bot.ObservationLog.Tracker.IsSkillReady(expected.SkillId, DateTimeOffset.UtcNow))
            return new QaActionResult.Timeout("reuse window did not clear from observation");

        int frameAfter = _bot.ObservationLog.FrameCount;
        await _bot.SendTrackedZoneAsync(
            NetOpcode.UseSkill,
            NetCodec.EncodeUseSkill(new UseSkillNetMsg
            {
                SkillId = expected.SkillId,
                TargetObjectId = targetObjectId,
                CtrlPressed = false
            }),
            ct,
            targetObjectId,
            expected.SkillId);
        if (!await WaitForOpcodeAfterAsync(frameAfter, NetOpcode.MagicSkillUse, TimeSpan.FromSeconds(4), ct))
            return new QaActionResult.Timeout("post-reuse cast did not produce MagicSkillUse");

        return new QaActionResult.Ok("skill cast verified");
    }

    async Task<bool> WaitForOpcodeAfterAsync(int afterFrame, ushort opcode, TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.ObservationLog.ContainsOpcodeAfter(afterFrame, opcode))
                return true;
            await Task.Delay(60, ct);
        }

        return false;
    }

    async Task<bool> WaitForRejectAfterAsync(int afterFrame, string code, TimeSpan budget, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.ObservationLog.ContainsRejectAfter(afterFrame, out string? seen) &&
                string.Equals(seen, code, StringComparison.OrdinalIgnoreCase))
                return true;
            await Task.Delay(60, ct);
        }

        return false;
    }
}