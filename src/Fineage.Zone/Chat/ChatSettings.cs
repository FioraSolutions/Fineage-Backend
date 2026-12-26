namespace Fineage.Zone.Chat;

/// <summary>
/// Mobius <c>General.ini</c> chat keys (CT0 Interlude <c>GeneralConfig</c>).
/// Retail Interlude had no level gate on shout/trade; defaults here are <c>0</c> (allowed from level 1).
/// Mobius ships <c>MinimumChatLevel = 20</c> for shout; trade is hard-coded at 20 in <c>ChatTrade</c> — both are
/// configurable independently on Fineage.
/// </summary>
public sealed class ChatSettings
{
    /// <summary>Mobius <c>MinimumChatLevel</c> for <c>ChatShout</c>.</summary>
    public int ShoutMinLevel { get; init; }

    /// <summary>Trade channel minimum level (Mobius CT0 hard-codes 20 in <c>ChatTrade</c>).</summary>
    public int TradeMinLevel { get; init; }

    /// <summary>Mobius <c>JailDisableChat</c>: jail blocks outbound tell/shout/trade/hero (Say2) and channel handlers.</summary>
    public bool JailDisableChat { get; init; } = true;

    /// <summary>Retail parity: no shout/trade level gate unless configured.</summary>
    public static ChatSettings Default { get; } = new();

    public static ChatSettings FromEnvironment() => new()
    {
        ShoutMinLevel = ReadLevel("FINEAGE_CHAT_SHOUT_MIN_LEVEL", 0),
        TradeMinLevel = ReadLevel("FINEAGE_CHAT_TRADE_MIN_LEVEL", 0),
        JailDisableChat = !string.Equals(Environment.GetEnvironmentVariable("FINEAGE_JAIL_DISABLE_CHAT"), "0", StringComparison.Ordinal)
    };

    static int ReadLevel(string name, int fallback)
    {
        string? text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(text) || !int.TryParse(text, out int value))
            return fallback;
        return Math.Clamp(value, 0, 85);
    }
}