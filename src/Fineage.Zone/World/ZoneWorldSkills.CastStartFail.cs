using Fineage.Game.Skills;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius CT0 Interlude <c>Creature.beginCast</c> / <c>abortCast</c> when consumable destroy fails after cast economy started
/// (<c>L2J_Mobius_CT_0_Interlude/java/org/l2jmobius/gameserver/entity/actor/Creature.java</c> @ pinned <c>e4b90cdf</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Mobius <c>destroyItemByItemId</c> failure after reuse + initial MP were already applied: SysMsg
    /// <c>INCORRECT_ITEM_COUNT_2</c> (client id 351), <c>abortCast</c> (no MP/reuse refund, optional
    /// <see cref="IWorldEventPublisher.FanoutMagicSkillCanceled"/> when cast state was active), self
    /// <c>StatusUpdate</c> with current MP, then caller returns <see cref="SkillProtocol.ItemConsume"/>.
    /// </summary>
    string? FailCastStartAfterMobiusEconomy(ZoneSession? session, ZoneEntity player, bool castAnimationVisible)
    {
        if (session != null)
        {
            // Mobius beginCast ~1933: SystemMessageId.INCORRECT_ITEM_COUNT_2 (client id 351).
            SelfLine(session, SysMsgNotEnoughItems, "Incorrect item count.");
        }

        FanoutSelfCasterMpStatus(player);

        if (castAnimationVisible)
        {
            if (NetBridge != null && ActorAudience(player) is { Count: > 0 } watchers)
                NetBridge.FanoutMagicSkillCanceled(watchers, player.ObjectId);
            // Mobius Creature.abortCast: ActionFailed for the casting player when the cast had started.
            SendActionFailed(player);
        }

        ClearCastStartState(player);
        return SkillProtocol.ItemConsume;
    }

    void FanoutSelfCasterMpStatus(ZoneEntity player)
    {
        if (NetBridge == null)
            return;
        int[] self = [player.ObjectId];
        NetBridge.FanoutStatusUpdate(self, CasterMpStatus(player));
    }

    void ClearCastStartState(ZoneEntity player)
    {
        player.CastingUntilMs = 0;
        player.CastAbortUntilMs = 0;
        player.ChannelUntilMs = 0;
        player.ChannelSkillId = 0;
        player.ChannelSkillLevel = 0;
        player.ChannelNextTickMs = 0;
        player.ChannelLaunchMpPending = false;
        player.ChannelLaunchMpDueMs = 0;
        player.SkillCastChargeLaunchMp = false;
        SetPendingHit(player, null);
        if (player.Session is { } session)
        {
            player.Intent.PendingCastSkillId = 0;
            player.Intent.PendingCastTargetId = 0;
            player.Intent.PendingCastAtUnixMs = 0;
        }
    }
}