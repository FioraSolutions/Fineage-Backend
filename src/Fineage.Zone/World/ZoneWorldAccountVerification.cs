using Fineage.Accounts;
using Fineage.Game.Verification;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    VerificationNotice? VerificationRefusalForSession(
        ZoneSession session,
        AccountVerificationRestrictedAction action)
    {
        if (!AccountVerificationPolicy.EnforcementEnabled || _accounts == null || !session.Bound)
            return null;
        var character = _accounts.FindById(session.Account, session.ObjectId);
        if (character == null)
        {
            ZoneLog.Error(
                $"account verification check missing character account={session.Account} char={session.ObjectId}");
            return new VerificationNotice(
                "account.verification.missing_character",
                "Character data is missing; try again.");
        }

        AccountVerificationState state = _accounts.GetAccountVerificationState(session.Account);
        return AccountVerificationPolicy.RefusalForAction(
            action,
            character.Level,
            state.TotalPlaytimeSeconds,
            state.Verification);
    }

    string? VerificationEnterRefusal(ZoneSession session)
    {
        if (!AccountVerificationPolicy.EnforcementEnabled || _accounts == null || !session.Bound)
            return null;
        var character = _accounts.FindById(session.Account, session.ObjectId);
        if (character == null)
        {
            ZoneLog.Error(
                $"account verification enter missing character account={session.Account} char={session.ObjectId}");
            return "account_verification_missing_character";
        }

        AccountVerificationState state = _accounts.GetAccountVerificationState(session.Account);
        AccountVerificationDecision decision = AccountVerificationPolicy.Evaluate(
            character.Level,
            state.TotalPlaytimeSeconds,
            state.Verification);
        if (decision.PlayAccess != AccountVerificationPlayAccess.GatedUntilVerified)
            return null;
        return decision.Notice?.Key ?? "account_verification_required";
    }

    internal static SystemMessageMsg ToSystemMessage(VerificationNotice notice) => new()
    {
        Id = ChatProtocol.SystemPlain,
        Key = notice.Key,
        Params = [],
        Text = notice.Text,
    };

    void FanoutVerificationNotice(ZoneSession session, VerificationNotice notice)
    {
        SystemMessageMsg message = ToSystemMessage(notice);
        message = Localize(session, message);
        NetBridge?.FanoutSystemMessage(
            [session.ObjectId],
            new SystemMessageMsg
            {
                Id = message.Id,
                Text = message.Text,
                Params = message.Params ?? [],
                Key = message.Key,
            });
    }
}