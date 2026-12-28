using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly HerbCatalog _herbs = HerbCatalog.LoadDefault();

    bool IsHerb(int itemId) => _herbs.IsHerb(itemId);

    /// <summary>
    /// Mobius Player.doPickupItem herb branch: ItemSkills.useItem on the picker, then the ground item is destroyed (never enters the bag).
    /// HealPercent / ManaHealPercent restore a percent of max (1066 / 1068); buffs are 300 s abnormals through the shared buff path.
    /// Applied once per picked herb object.
    /// </summary>
    void UseHerbOnPickup(ZoneSession session, ZoneEntity player, ZoneEntity ground)
    {
        bool buffed = false, vitals = false;
        foreach (var (skill, level) in _herbs.EffectsOf(ground.GroundItemId))
        {
            switch (skill.Kind)
            {
                case HerbKind.HpPercent:
                    {
                        int hp = HerbCatalog.RestorePercent(player.CurHp, player.MaxHp, skill.AmountAt(level));
                        player.CurHp += hp;
                        vitals = true;
                        NotifyLine(session.ObjectId, _herbs.HpRestoredMessage, $"{hp} HP has been restored.");
                        break;
                    }
                case HerbKind.MpPercent:
                    {
                        int mp = HerbCatalog.RestorePercent(player.CurMp, player.MaxMp, skill.AmountAt(level));
                        player.CurMp += mp;
                        vitals = true;
                        NotifyLine(session.ObjectId, _herbs.MpRestoredMessage, $"{mp} MP has been restored.");
                        break;
                    }
                default:
                    // Self-cast like ItemSkills: caster = target = picker.
                    CastBuff(player, player, skill.SkillId, level, skill.AbnormalLevel, skill.DurationSeconds);
                    buffed = true;
                    break;
            }
        }

        if (buffed)
            FanoutAbnormal(player);
        if (vitals)
        {
            FanoutVitals(player, new StatusUpdateMsg
            {
                ObjectId = player.ObjectId,
                WireGeneration = RequireWireGeneration(player),
                AttributeIds = [InterludeStatus.CurHp, InterludeStatus.MaxHp, InterludeStatus.CurMp, InterludeStatus.MaxMp],
                Values = [player.CurHp, player.MaxHp, player.CurMp, player.MaxMp]
            });
        }

        PickUpGroundItem(player, ground);
        ZoneLog.Info($"herb object={session.ObjectId} ground={ground.ObjectId} item={ground.GroundItemId} hp={player.CurHp}/{player.MaxHp} mp={player.CurMp}/{player.MaxMp}");
    }

    /// <summary>Test: drop one ground stack next to <paramref name="player"/> and return its object id.</summary>
    internal int PlaceGround(ZoneEntity player, int itemId, int count = 1)
    {
        using (_affinity.Step())
        {
            long now = NowUnixMs();
            var move = BeginLedgerMove(LedgerTxKind.Loot, 0, 0);
            var ground = SpawnGroundStack(itemId, count, player.X, player.Y, player.Z, 0, [player],
                expireAtMs: now + (IsHerb(itemId) ? HerbAutoDestroyMs : GroundItemAutoDestroyMs))
                ?? throw new ArgumentException($"item {itemId} cannot be placed", nameof(itemId));
            PostOntoGround(move, LedgerAccount.Of(SystemAccount.DropSource), ground);
            move.Commit(LedgerHoldingsOf);
            return ground.ObjectId;
        }
    }

    internal bool GroundObjectExists(int objectId)
    {
        using (_affinity.Step())
            return _byId.ContainsKey(objectId);
    }
}
