namespace Fineage.Game.AntiBot;

public readonly record struct BotSuspicionSessionContext(
    int CharacterObjectId,
    string Account,
    string ClientIpKey,
    string ClientSubnetKey);