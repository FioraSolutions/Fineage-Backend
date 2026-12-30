using Fineage.Protocol;

namespace Fineage.Zone.Party;

/// <summary>Party system messages. <see cref="Fineage.Protocol.SystemMessageMsg.Text"/> is what the client shows.</summary>
internal static class PartyLines
{
    public static SystemMessageMsg YouInvitedToParty(string targetName) =>
        Line(PartyProtocol.SysMsgYouInvitedToParty, $"You have invited {targetName} to your party.", targetName);

    public static SystemMessageMsg OnlyLeaderCanInvite() =>
        Line(PartyProtocol.SysMsgOnlyLeaderCanInvite, "Only the leader can give out invitations.");

    public static SystemMessageMsg YouJoinedParty(string leaderName) =>
        Line(PartyProtocol.SysMsgYouJoinedParty, $"You have joined {leaderName}'s party.", leaderName);

    public static SystemMessageMsg MemberJoined(string memberName) =>
        Line(PartyProtocol.SysMsgMemberJoined, $"{memberName} has joined the party.", memberName);

    public static SystemMessageMsg YouLeftParty() =>
        Line(PartyProtocol.SysMsgYouLeftParty, "You have withdrawn from the party.");

    public static SystemMessageMsg MemberLeft(string memberName) =>
        Line(PartyProtocol.SysMsgMemberLeft, $"{memberName} has left the party.", memberName);

    public static SystemMessageMsg YouExpelled() =>
        Line(PartyProtocol.SysMsgYouExpelled, "You have been expelled from the party.");

    public static SystemMessageMsg MemberExpelled(string memberName) =>
        Line(PartyProtocol.SysMsgMemberExpelled, $"{memberName} was expelled from the party.", memberName);

    public static SystemMessageMsg PartyDispersed() =>
        Line(PartyProtocol.SysMsgPartyDispersed, "The party has dispersed.");

    public static SystemMessageMsg PartyFull() =>
        Line(PartyProtocol.SysMsgPartyFull, "The party is full.");

    public static SystemMessageMsg TargetInAnotherParty(string targetName) =>
        Line(PartyProtocol.SysMsgTargetInAnotherParty,
            $"{targetName} is a member of another party and cannot be invited.", targetName);

    public static SystemMessageMsg NewPartyLeader(string leaderName) =>
        Line(PartyProtocol.SysMsgNewPartyLeader, $"{leaderName} has become the party leader.", leaderName);

    static SystemMessageMsg Line(int id, string text, params string[] args) => new()
    {
        Id = id,
        Text = text,
        Params = args
    };
}