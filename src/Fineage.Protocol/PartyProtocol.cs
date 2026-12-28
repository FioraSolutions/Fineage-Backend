namespace Fineage.Protocol;

/// <summary>
/// Mobius CT0 Interlude party lifecycle <c>SystemMessageId</c> values used by <c>Party.java</c>,
/// <c>RequestJoinParty.java</c> and <c>RequestAnswerJoinParty.java</c>.
/// </summary>
public static class PartyProtocol
{
    public const int SysMsgYouInvitedToParty = 105;
    public const int SysMsgYouJoinedParty = 106;
    public const int SysMsgMemberJoined = 107;
    public const int SysMsgMemberLeft = 108;
    public const int SysMsgYouLeftParty = 200;
    public const int SysMsgMemberExpelled = 201;
    public const int SysMsgYouExpelled = 202;
    public const int SysMsgPartyDispersed = 203;
    public const int SysMsgOnlyLeaderCanInvite = 154;
    public const int SysMsgPartyFull = 155;
    public const int SysMsgTargetInAnotherParty = 160;
    public const int SysMsgNewPartyLeader = 1384;
}