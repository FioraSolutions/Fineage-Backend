using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>BE-6 (#1426): only unrecoverable gameplay state closes a connection on outbound send failure.</summary>
static class OutboundSendFailurePolicy
{
    public static bool DisconnectOnMailboxRejection(ushort opcode) => opcode switch
    {
        NetOpcode.EntitySpawn or NetOpcode.EntityDespawn or NetOpcode.EntityDie or NetOpcode.InventoryUpdate
            or NetOpcode.ItemList or NetOpcode.DropItem or NetOpcode.GetItem => true,
        _ => false
    };
}