using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>
/// Per-connection burst limit for economy-impacting Zone opcodes (#1193). Complements the flat
/// <see cref="MessageRateGate"/> without counting movement or chat toward the same bucket.
/// </summary>
public sealed class EconomyOpcodeRateGate
{
    public const int MaxEconomyMessagesPerSecond = 40;

    static readonly ushort[] EconomyOpcodes =
    [
        NetOpcode.PickupRequest,
        NetOpcode.DropItemRequest,
        NetOpcode.DestroyItemRequest,
        NetOpcode.RequestCrystallizeItem,
        NetOpcode.RequestBuyItem,
        NetOpcode.RequestSellItem,
        NetOpcode.RequestMultiSellChoose,
        NetOpcode.RequestPreviewItem,
        NetOpcode.TradeRequest,
        NetOpcode.TradeAnswerRequest,
        NetOpcode.TradeAddItemRequest,
        NetOpcode.TradeDoneRequest,
        NetOpcode.PrivateStoreBuy,
        NetOpcode.PrivateStoreSellTo,
        NetOpcode.SetPrivateStoreBuy,
        NetOpcode.SetPrivateStoreSell,
        NetOpcode.WarehouseDepositRequest,
        NetOpcode.WarehouseWithdrawRequest,
        NetOpcode.PackageSendRequest,
        NetOpcode.RecipeMakeSelf,
        NetOpcode.RecipeShopMakeItem,
        NetOpcode.ManorCommand,
    ];

    static readonly HashSet<ushort> EconomySet = new(EconomyOpcodes);

    int _windowStart = Environment.TickCount;
    int _count;

    public bool IsEconomyOpcode(ushort opcode) => EconomySet.Contains(opcode);

    public bool TryConsume(ushort opcode)
    {
        if (!EconomySet.Contains(opcode))
            return true;

        int now = Environment.TickCount;
        if (unchecked(now - _windowStart) >= 1000)
        {
            _windowStart = now;
            _count = 0;
        }

        if (_count >= MaxEconomyMessagesPerSecond)
            return false;

        _count++;
        return true;
    }
}