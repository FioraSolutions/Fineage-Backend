using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius RequestAutoSoulShot persistence: <c>character_auto_shots</c> rows per enabled shot item id; restore on
/// enter and re-fanout <c>ExAutoSoulShot</c> after the enter burst (charge state is never stored).
/// </summary>
public sealed partial class ZoneWorld
{
    void LoadAutoShots(ZoneEntity entity, CharacterRecord? stored)
    {
        entity.AutoShots.Clear();
        if (stored?.AutoShotItemIds == null)
            return;
        foreach (int itemId in stored.AutoShotItemIds)
            entity.AutoShots.Add(itemId);
    }

    void SaveAutoShots(ZoneSession session, ZoneEntity entity)
    {
        if (!_persist.Enabled)
            return;
        var rows = entity.AutoShots.ToArray();
        try
        {
            if (!_persist.ReplaceAutoShots(session, rows))
                ZoneLog.Warn(
                    $"auto_shot persist refused account={session.Account} char={session.ObjectId} count={rows.Length}");
        }
        catch (Exception ex)
        {
            ZoneLog.Warn($"auto_shot persist failed account={session.Account} char={session.ObjectId}: {ex.Message}");
        }
    }

    /// <summary>
    /// Mobius enter-world restore for auto-shot UI: drop ids that are gone or not shots, then enable the rest on the client.
    /// </summary>
    internal void NetEnterWorldRestoreAutoShots(ZoneSession session)
    {
        if (!TryPlayer(session, out var player) || player.Inventory == null)
            return;
        bool pruned = false;
        foreach (int itemId in player.AutoShots.ToList())
        {
            var stack = player.Inventory.FindByItemId(itemId);
            if (stack == null)
            {
                ZoneLog.Warn(
                    $"auto_shot prune missing item_id={itemId} account={session.Account} char={session.ObjectId}");
                player.AutoShots.Remove(itemId);
                pruned = true;
                continue;
            }

            if (!IsShot(stack.Template))
            {
                ZoneLog.Warn(
                    $"auto_shot prune invalid item_id={itemId} account={session.Account} char={session.ObjectId}");
                player.AutoShots.Remove(itemId);
                pruned = true;
                continue;
            }

            NetBridge?.FanoutAutoSoulShot([player.ObjectId], itemId, enabled: true);
        }

        if (pruned)
            SaveAutoShots(session, player);
    }
}