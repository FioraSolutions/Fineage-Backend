using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fineage.Login.Verification;

public sealed class HttpTelegramBotClient : ITelegramBotClient
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    readonly HttpClient _http;
    readonly string _token;

    public HttpTelegramBotClient(HttpClient http, string botToken)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        if (string.IsNullOrWhiteSpace(botToken))
            throw new ArgumentException("bot token required", nameof(botToken));
        _token = botToken.Trim();
    }

    public Task SendContactRequestAsync(long chatId, string text, CancellationToken cancellationToken = default) =>
        PostAsync(
            "sendMessage",
            new SendMessagePayload(
                chatId,
                text,
                new ReplyMarkup(
                    new KeyboardButton[] { new("Share phone", RequestContact: true) },
                    ResizeKeyboard: true,
                    OneTimeKeyboard: true)),
            cancellationToken);

    public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken = default) =>
        PostAsync("sendMessage", new SendMessagePayload(chatId, text, null), cancellationToken);

    async Task PostAsync(string method, SendMessagePayload payload, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http
            .PostAsJsonAsync($"https://api.telegram.org/bot{_token}/{method}", payload, JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    sealed record SendMessagePayload(
        [property: JsonPropertyName("chat_id")] long ChatId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("reply_markup")] ReplyMarkup? ReplyMarkup);

    sealed record ReplyMarkup(
        [property: JsonPropertyName("keyboard")] KeyboardButton[] Keyboard,
        [property: JsonPropertyName("resize_keyboard")] bool ResizeKeyboard,
        [property: JsonPropertyName("one_time_keyboard")] bool OneTimeKeyboard);

    sealed record KeyboardButton(
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("request_contact")] bool RequestContact);
}