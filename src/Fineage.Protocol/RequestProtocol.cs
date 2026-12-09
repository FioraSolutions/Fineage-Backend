namespace Fineage.Protocol;

/// <summary>
/// The one ask timeout between two players. Mobius CT0 Interlude <c>Player.REQUEST_TIMEOUT = 15</c>
/// (<c>entity/actor/Player.java:396</c>) is refreshed by <c>onTransactionRequest</c> on every ask
/// (<c>Player.java:5852-5856</c>) and read by <c>isProcessingRequest</c> / <c>isRequestExpired</c>
/// (<c>Player.java:5835-5864</c>); <c>network/holders/RequestPartner.java:31</c> clears its own state after the same
/// 15 s: trade, party, clan, duel and alliance asks all wait 15 s.
/// The pending-request board is the only reader of <see cref="TimeoutSeconds"/>; every ask records its deadline once,
/// and on expiry one stage sends the line of the ask kind (119 for trade, 135 for a party invite, 224 for a clan
/// invite, 1931/1936 for a duel). Mobius itself sends no line when an ask merely lapses: the retail client's dialog
/// times out and answers "no", and the answer packet sends these lines (<c>AnswerTradeRequest</c>,
/// <c>RequestAnswerJoinPledge</c>, <c>RequestDuelAnswerStart</c>, <c>JoinParty(0)</c>). The zone answers on the
/// client's behalf so the line shows once, and the late answer finds the ask already cleared.
/// </summary>
public static class RequestProtocol
{
    public const int TimeoutSeconds = 15;

    public const long TimeoutMs = TimeoutSeconds * 1000L;

    /// <summary>
    /// Mobius 153 <c>S1_IS_BUSY_PLEASE_TRY_AGAIN_LATER</c> ("$s1 is busy. Please try again later."), sent when the
    /// target still has an unanswered ask (<c>RequestPartner.setRequest</c> <c>RequestPartner.java:101-107</c>,
    /// <c>RequestJoinParty.java:164-171</c>, <c>RequestDuelStart.java:149, 172</c>).
    /// </summary>
    public const int SysMsgTargetBusy = 153;

    /// <summary>
    /// Mobius 164 <c>WAITING_FOR_ANOTHER_REPLY</c>: the asker itself still waits on an ask
    /// (<c>RequestPartner.java:109-113</c>, <c>RequestJoinParty.java:158-162</c>).
    /// </summary>
    public const int SysMsgWaitingForReply = 164;

    /// <summary>Mobius 119 <c>S1_HAS_DENIED_YOUR_REQUEST_TO_TRADE</c>.</summary>
    public const int SysMsgTradeRequestExpired = 119;

    /// <summary>Mobius 135 <c>S1_DID_NOT_REPLY_TO_YOUR_INVITATION_YOUR_INVITE_HAS_BEEN_CANCELED</c>.</summary>
    public const int SysMsgPartyInviteExpired = 135;

    /// <summary>Mobius 224 <c>S1_DID_NOT_RESPOND_INVITATION_TO_THE_CLAN_HAS_BEEN_CANCELLED</c>.</summary>
    public const int SysMsgClanInviteExpired = 224;

    /// <summary>
    /// Mobius 477 <c>NO_RESPONSE_INVITATION_TO_JOIN_AN_ALLIANCE_HAS_BEEN_CANCELLED</c>: what the requestor gets when the
    /// answerer's reply is "no" (<c>RequestAnswerJoinAlly.java:52-55</c>).
    /// </summary>
    public const int SysMsgAllyInviteExpired = 477;

    /// <summary>Mobius 1931 <c>S1_HAS_DECLINED_YOUR_CHALLENGE_TO_A_DUEL</c>.</summary>
    public const int SysMsgDuelDeclined = 1931;

    /// <summary>Mobius 1936 <c>THE_OPPOSING_PARTY_HAS_DECLINED_YOUR_CHALLENGE_TO_A_DUEL</c>.</summary>
    public const int SysMsgPartyDuelDeclined = 1936;
}
