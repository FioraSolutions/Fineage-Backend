namespace Fineage.Net.Contract;

/// <summary>Upper bounds for client-originated wire fields before allocation (#1193).</summary>
public static class NetCodecLimits
{
    /// <summary>Interlude account name (TCP <see cref="Fineage.Accounts.NameRules"/>).</summary>
    public const int MaxAuthAccountUtf8Bytes = 64;

    /// <summary>Password / credential string on Login TCP before policy checks.</summary>
    public const int MaxAuthPasswordUtf8Bytes = 128;

    /// <summary>Opaque handoff token (32 raw bytes base64url ≈ 43).</summary>
    public const int MaxHandoffTokenUtf8Bytes = 96;

    public const int MaxHelloClientNameUtf8Bytes = 64;

    public const int MaxCharacterNameUtf8Bytes = 32;

    /// <summary>Lobby character roster slots (Interlude).</summary>
    public const int MaxCharacterRosterEntries = 7;

    /// <summary>Game servers shown on the Interlude server-select list.</summary>
    public const int MaxServerListEntries = 32;

    public const int MaxServerStatusUtf8Bytes = 16;
    public const int MaxServerTrafficUtf8Bytes = 16;
    public const int MaxServerTypeUtf8Bytes = 32;
    public const int MaxGameServerNameUtf8Bytes = 64;
    public const int MaxGameServerHostUtf8Bytes = 128;

    /// <summary>Lines in one shop buy/sell request (Mobius lists are small; cap abuse).</summary>
    public const int MaxShopRequestLines = 64;

    public const int MaxPreviewItemIds = 64;
}