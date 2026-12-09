namespace Fineage.Protocol;

/// <summary>
/// The one ask timeout between two players. Mobius <c>Player.REQUEST_TIMEOUT = 15</c>
/// (<c>model/actor/Player.java:371</c>) is refreshed by <c>onTransactionRequest</c> on every ask
/// (<c>model/actor/Player.java:5526-5529</c>) and read by <c>isRequestExpired</c> / <c>isProcessingRequest</c>
/// (<c>model/actor/Player.java:5509-5518, 5536-5538</c>): trade, party, clan and duel asks all wait the same 15 s.
/// The pending-request board is the only reader of <see cref="TimeoutSeconds"/>; every ask records its deadline once,
/// and on expiry one stage sends the line of the ask kind (119 for trade, 135 for a party invite, 224 for a clan
/// invite, 1931/1936 for a duel), as the retail client shows.
/// </summary>
public static class RequestProtocol
{
    public const int TimeoutSeconds = 15;

    public const long TimeoutMs = TimeoutSeconds * 1000L;

    /// <summary>
    /// Mobius 153 <c>C1_IS_ON_ANOTHER_TASK_PLEASE_TRY_AGAIN_LATER</c> (<c>SystemMessageId.java:505</c>), sent when the
    /// target still has an unanswered ask (<c>Request.java:100-105</c>, <c>RequestJoinParty.java:187-190</c>,
    /// <c>TradeRequest.java:123-128</c>).
    /// </summary>
    public const int SysMsgTargetBusy = 153;

    /// <summary>
    /// Mobius 164 <c>WAITING_FOR_ANOTHER_REPLY</c> (<c>SystemMessageId.java:538</c>): the asker itself still waits on an
    /// ask (<c>Request.java:107-111</c>, <c>RequestJoinParty.java:175-178</c>).
    /// </summary>
    public const int SysMsgWaitingForReply = 164;

    /// <summary>Mobius 119 <c>C1_HAS_DENIED_YOUR_REQUEST_TO_TRADE</c> (<c>SystemMessageId.java:404</c>).</summary>
    public const int SysMsgTradeRequestExpired = 119;

    /// <summary>Mobius 135 <c>C1_DID_NOT_REPLY_TO_YOUR_INVITATION</c> (<c>SystemMessageId.java:451</c>).</summary>
    public const int SysMsgPartyInviteExpired = 135;

    /// <summary>Mobius 224 <c>S1_DID_NOT_RESPOND_INVITATION_TO_THE_CLAN</c> (<c>SystemMessageId.java:718</c>).</summary>
    public const int SysMsgClanInviteExpired = 224;

    /// <summary>Mobius 1931 <c>C1_HAS_DECLINED_YOUR_CHALLENGE_TO_A_DUEL</c> (<c>SystemMessageId.java:5838</c>).</summary>
    public const int SysMsgDuelDeclined = 1931;

    /// <summary>Mobius 1936 <c>THE_OPPOSING_PARTY_HAS_DECLINED_YOUR_CHALLENGE</c> (<c>SystemMessageId.java:5854</c>).</summary>
    public const int SysMsgPartyDuelDeclined = 1936;
}
