using Fineage.Game;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// aCis player bow MP per shot (<c>Creature.doAttack</c> bow branch): raw <c>weaponItem.getMpConsume()</c>,
/// paid before <c>doAttackHitByBow</c> / <c>reduceArrowCount</c>. Insufficient MP aborts with SysMsg
/// <see cref="SysMsgNotEnoughMp"/> and does not consume arrows.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis uses <c>weaponItem.getMpConsume()</c> directly (not <c>CreatureStat.getMpConsume</c>).</summary>
    internal static int BowShotMpCost(ItemTemplate weapon) => Math.Max(0, weapon.MpConsume);

    /// <summary>
    /// Pay bow shot MP or refuse the swing. Returns false when MP was short (attack aborted, no arrow spent).
    /// </summary>
    bool TryPayBowShotMp(ZoneSession session, ZoneEntity player, ItemTemplate bow)
    {
        int cost = BowShotMpCost(bow);
        if (cost <= 0)
            return true;
        if (player.CurMp < cost)
        {
            RefuseBowInsufficientMp(session, player);
            return false;
        }

        player.CurMp = Math.Max(0, player.CurMp - cost);
        NetBridge?.FanoutStatusUpdate([session.ObjectId], CasterMpStatus(player));
        return true;
    }

    void RefuseBowInsufficientMp(ZoneSession session, ZoneEntity player)
    {
        AbortAttack(player, "bow-no-mp");
        ShotNotice(session, SysMsgNotEnoughMp, "Not enough MP.");
    }
}