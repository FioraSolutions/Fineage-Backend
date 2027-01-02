using System.Collections.Concurrent;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;

namespace Fineage.Login.Verification;

public sealed class TelegramVerificationHandler
{
    readonly IAccountStore _store;
    readonly AccountBanGate _bans;
    readonly AccountVerificationLinkTokens _linkTokens;
    readonly PhoneVerificationHasher _phoneHasher;
    readonly ITelegramBotClient _telegram;
    readonly TimeProvider _time;
    readonly ConcurrentDictionary<long, PendingContact> _pendingByTelegram = new();

    public TelegramVerificationHandler(
        IAccountStore store,
        AccountBanGate bans,
        AccountVerificationLinkTokens linkTokens,
        PhoneVerificationHasher phoneHasher,
        ITelegramBotClient telegram,
        TimeProvider time)
    {
        _store = store;
        _bans = bans;
        _linkTokens = linkTokens;
        _phoneHasher = phoneHasher;
        _telegram = telegram;
        _time = time;
    }

    public async Task<bool> HandleUpdateAsync(JsonElement update, CancellationToken cancellationToken)
    {
        if (!update.TryGetProperty("message", out JsonElement message))
            return true;

        if (message.TryGetProperty("contact", out JsonElement contact))
            return await HandleContactAsync(message, contact, cancellationToken).ConfigureAwait(false);

        if (message.TryGetProperty("text", out JsonElement textEl)
            && textEl.ValueKind == JsonValueKind.String)
        {
            string? text = textEl.GetString();
            if (text != null && text.StartsWith("/start", StringComparison.Ordinal))
                return await HandleStartAsync(message, text, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    async Task<bool> HandleStartAsync(JsonElement message, string text, CancellationToken cancellationToken)
    {
        if (!TryGetUser(message, out long userId, out long chatId))
            return true;

        string? token = ExtractVerifyToken(text);
        if (token == null)
        {
            await _telegram.SendTextAsync(chatId, $"Send the verification link from the {FineagePublicEndpoints.AccountPagePrompt}.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (!_linkTokens.TryConsume(token, out string account, out AccountVerificationLinkTokens.LinkTokenFailure failure))
        {
            string reply = failure switch
            {
                AccountVerificationLinkTokens.LinkTokenFailure.Expired =>
                    $"This verification link has expired. Start again from the {FineagePublicEndpoints.AccountPagePrompt}.",
                AccountVerificationLinkTokens.LinkTokenFailure.Reused =>
                    $"This verification link was already used. Start again from the {FineagePublicEndpoints.AccountPagePrompt}.",
                _ =>
                    $"This verification link is invalid. Start again from the {FineagePublicEndpoints.AccountPagePrompt}.",
            };
            await _telegram.SendTextAsync(chatId, reply, cancellationToken).ConfigureAwait(false);
            return true;
        }

        AccountVerificationState state = _store.GetAccountVerificationState(account);
        if (state.Verification.IsEffectivelyVerified)
        {
            if (state.Verification.TelegramUserId is { } bound && bound != userId)
            {
                await _telegram.SendTextAsync(
                        chatId,
                        "This account is already verified with a different Telegram profile.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }
        }
        else if (state.Verification.ReverifyRequired
                 && state.Verification.TelegramUserId is { } prior
                 && prior != userId)
        {
            await _telegram.SendTextAsync(
                    chatId,
                    "Use the same Telegram profile linked to this account, or contact support.",
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        long nowUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
        if (_bans.IsAccountLoginBanned(account, nowUnixMs, out _))
        {
            await _telegram.SendTextAsync(chatId, "This game account cannot be verified.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (_store.TryGetAccountByTelegramUserId(userId, out string telegramOwner))
        {
            if (_bans.IsAccountLoginBanned(telegramOwner, nowUnixMs, out _))
            {
                await _telegram.SendTextAsync(chatId, "This identity cannot be used for verification.", cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }

            if (!AccountLoginNames.EqualsNormalized(telegramOwner, account))
            {
                await _telegram.SendTextAsync(chatId, "This Telegram profile is already linked to another game account.", cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }
        }

        _pendingByTelegram[userId] = new PendingContact(account, _time.GetUtcNow());
        await _telegram.SendContactRequestAsync(
                chatId,
                "Tap the button below and share your own phone contact to finish verification.",
                cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    async Task<bool> HandleContactAsync(JsonElement message, JsonElement contact, CancellationToken cancellationToken)
    {
        if (!TryGetUser(message, out long userId, out long chatId))
            return true;

        if (!contact.TryGetProperty("user_id", out JsonElement contactUserEl)
            || contactUserEl.ValueKind != JsonValueKind.Number
            || !contactUserEl.TryGetInt64(out long contactUserId))
        {
            await _telegram.SendTextAsync(chatId, "Could not read the shared contact. Try again.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (contactUserId != userId)
        {
            await _telegram.SendTextAsync(
                    chatId,
                    "Share your own contact from the button — forwarded contacts from another user are not accepted.",
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (!_pendingByTelegram.TryGetValue(userId, out PendingContact? pending) || pending is null)
        {
            await _telegram.SendTextAsync(
                    chatId,
                    $"Open the verification link from the {FineagePublicEndpoints.AccountPagePrompt} first, then share your contact.",
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (!contact.TryGetProperty("phone_number", out JsonElement phoneEl) || phoneEl.ValueKind != JsonValueKind.String)
        {
            await _telegram.SendTextAsync(chatId, "The contact did not include a phone number.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        string? rawPhone = phoneEl.GetString();
        string? normalized = PhoneNumberNormalizer.TryNormalize(rawPhone);
        if (normalized == null)
        {
            await _telegram.SendTextAsync(chatId, "That phone number is not valid for verification.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        string account = pending.Account;
        AccountVerificationState state = _store.GetAccountVerificationState(account);
        byte[] salt = PhoneVerificationHasher.CreateSalt();
        byte[] phoneHash = _phoneHasher.HashNormalizedPhone(normalized, salt);
        long nowUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds();

        AccountVerificationIdentityRefusal refusal = AccountVerificationIdentityPolicy.CheckContactBinding(
            _store,
            _bans,
            _phoneHasher,
            nowUnixMs,
            account,
            userId,
            normalized,
            state.Verification);
        if (refusal != AccountVerificationIdentityRefusal.None)
        {
            string reply = refusal switch
            {
                AccountVerificationIdentityRefusal.TelegramUsedByOtherAccount =>
                    "This Telegram profile is already linked to another game account.",
                AccountVerificationIdentityRefusal.PhoneUsedByOtherAccount =>
                    "This phone number is already linked to another game account.",
                AccountVerificationIdentityRefusal.IdentityLinkedToBannedAccount =>
                    "This identity cannot be used for verification.",
                AccountVerificationIdentityRefusal.AlreadyVerifiedDifferentIdentity =>
                    "This account is already verified with a different Telegram profile.",
                _ => "Verification was refused.",
            };
            await _telegram.SendTextAsync(chatId, reply, cancellationToken).ConfigureAwait(false);
            return true;
        }

        DateTimeOffset verifiedAt = _time.GetUtcNow();
        bool ok = _store.TrySetAccountVerification(account, userId, phoneHash, salt, verifiedAt, reverifyRequired: false);
        _pendingByTelegram.TryRemove(userId, out _);
        if (!ok)
        {
            await _telegram.SendTextAsync(chatId, "Verification could not be saved. Try again later.", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        await _telegram.SendTextAsync(chatId, "Your account is verified. You can return to the game.", cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    static string? ExtractVerifyToken(string text)
    {
        string trimmed = text.Trim();
        int space = trimmed.IndexOf(' ');
        if (space < 0)
            return null;
        string payload = trimmed[(space + 1)..].Trim();
        return AccountVerificationLinkTokens.TryNormalizeToken(payload, out string token) ? token : null;
    }

    static bool TryGetUser(JsonElement message, out long userId, out long chatId)
    {
        userId = 0;
        chatId = 0;
        if (!message.TryGetProperty("from", out JsonElement from)
            || !from.TryGetProperty("id", out JsonElement fromId)
            || fromId.ValueKind != JsonValueKind.Number
            || !fromId.TryGetInt64(out userId))
            return false;

        if (!message.TryGetProperty("chat", out JsonElement chat)
            || !chat.TryGetProperty("id", out JsonElement chatIdEl)
            || chatIdEl.ValueKind != JsonValueKind.Number
            || !chatIdEl.TryGetInt64(out chatId))
            return false;

        return true;
    }

    sealed record PendingContact(string Account, DateTimeOffset StartedAtUtc);
}