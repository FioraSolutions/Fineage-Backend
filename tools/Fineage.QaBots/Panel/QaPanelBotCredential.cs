namespace Fineage.QaBots.Panel;

public sealed record QaPanelBotCredential(
    int BotId,
    string Account,
    string Password,
    string? CharacterName);