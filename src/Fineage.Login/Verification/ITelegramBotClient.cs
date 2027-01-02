namespace Fineage.Login.Verification;

public interface ITelegramBotClient
{
    Task SendContactRequestAsync(long chatId, string text, CancellationToken cancellationToken = default);

    Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken = default);
}