using Fineage.Game;
using Fineage.Protocol;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Admin-path rebuild after a GM class/level dump. Mobius keeps combat attrs in live <c>calcStat</c>; Fineage caches
    /// maxima / speeds / penalties, so those must be rebuilt once the new <see cref="ZoneEntity.LearnedSkills"/> book is
    /// in place. Order: known+gear skills → weight/grade penalties → maxima → speeds. Ordinary level-up and trainer
    /// SP-learn keep their own paths and do not call this.
    /// </summary>
    internal void RefreshPlayerDerivedState(ZoneEntity player, bool fillHpMp)
    {
        if (player.Kind != ZoneEntityKind.Player)
            throw new ArgumentException($"Derived-state refresh requires a player, got object={player.ObjectId} kind={player.Kind}.", nameof(player));

        if (!PlayerClasses.TryGet(player.ClassId, out var template) || template == null)
        {
            ZoneLog.Error($"player-derived-state unknown classId={player.ClassId} object={player.ObjectId}");
            throw new InvalidOperationException($"Player class template {player.ClassId} is missing for object {player.ObjectId}.");
        }

        player.BaseRunSpeed = template.RunSpeed;
        player.BaseWalkSpeed = template.WalkSpeed;
        player.Dex = template.Dex;

        RefreshKnownSkills(player);
        RefreshGearSkills(player);
        RefreshWeightPenalty(player);
        RefreshGradePenalty(player);
        RefreshPlayerMaxima(player, fanout: false);
        if (fillHpMp)
        {
            player.CurHp = player.MaxHp;
            player.CurMp = player.MaxMp;
            player.CurCp = player.MaxCp;
        }
        else
        {
            player.CurHp = Math.Clamp(player.CurHp, 0, player.MaxHp);
            player.CurMp = Math.Clamp(player.CurMp, 0, player.MaxMp);
            player.CurCp = Math.Clamp(player.CurCp, 0, player.MaxCp);
        }
        RefreshRunSpeedAndFanout(player);
    }

    /// <summary>Publish the finished admin transition; no frame may observe a half-rebuilt book or stat line.</summary>
    void FanoutPlayerDerivedState(ZoneEntity player)
    {
        if (player.Session == null)
            return;

        FanoutNetMoveType(player);
        FanoutMoveType(player);
        if (NetBridge == null)
            return;

        int[] self = [player.ObjectId];
        var vitals = BuildUserInfoVitals(player);
        NetBridge.FanoutSkillList(self, Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
        NetBridge.FanoutStatusUpdate(self, new StatusUpdateMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
            AttributeIds =
            [
                InterludeStatus.Level,
                InterludeStatus.CurCp,
                InterludeStatus.MaxCp,
                InterludeStatus.CurHp,
                InterludeStatus.MaxHp,
                InterludeStatus.CurMp,
                InterludeStatus.MaxMp
            ],
            Values =
            [
                player.Level,
                vitals.CurCp,
                vitals.MaxCp,
                player.CurHp,
                player.MaxHp,
                player.CurMp,
                player.MaxMp
            ]
        });
        SelfUserInfo(player);
        NetBridge.FanoutPlayerStats(self, new PlayerStatsMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
            Level = player.Level,
            Exp = player.Exp,
            Sp = player.Sp,
            Hp = player.CurHp,
            MaxHp = player.MaxHp,
            Mp = player.CurMp,
            MaxMp = player.MaxMp,
            Cp = vitals.CurCp,
            MaxCp = vitals.MaxCp
        });

        FanoutCharInfoPeers(player);
    }

    /// <summary>
    /// Mobius player MaxHp/MaxMp: class table + equipped item flat maxHp/maxMp (jewelry etc.).
    /// Call after equip/unequip and on enter once inventory/gear skills are ready.
    /// </summary>
    internal bool RefreshPlayerMaxima(ZoneEntity player, bool fanout = true)
    {
        if (player.Kind != ZoneEntityKind.Player)
            return false;
        if (!PlayerClasses.TryGet(player.ClassId, out var template) || template == null)
            return false;

        int level = Math.Max(1, player.Level);
        var attrs = EffectiveAttributes(player, template);
        int maxHp = template.HpForConBonus(level, attrs.ConBonus);
        int maxMp = template.MpForMenBonus(level, attrs.MenBonus);
        int maxCp;
        try { maxCp = template.CpForConBonus(level, attrs.ConBonus); }
        catch (ArgumentOutOfRangeException) { maxCp = template.MaxCp; }
        if (player.Inventory != null)
        {
            foreach (var item in player.Inventory.Items)
            {
                if (!item.IsEquipped)
                    continue;
                maxHp += Math.Max(0, item.Template.MaxHp);
                maxMp += Math.Max(0, item.Template.MaxMp);
                maxCp += Math.Max(0, item.Template.MaxCp);
            }

            // Mobius augmentation <add stat="maxHp/maxMp/maxCp"> on equipped pieces rides the same calcStat.
            var aug = Augmentation.AugmentationStatMods.MaxVitalsBonuses(player.Inventory, _augmentation);
            maxHp += aug.Hp;
            maxMp += aug.Mp;
            maxCp += aug.Cp;
        }

        var mods = PlayerStatMods(player);
        maxHp = Math.Max(1, mods.Apply(CombatStat.MaxHp, maxHp));
        maxMp = Math.Max(1, mods.Apply(CombatStat.MaxMp, maxMp));
        maxCp = Math.Max(0, mods.Apply(CombatStat.MaxCp, maxCp));
        bool changed = player.MaxHp != maxHp || player.MaxMp != maxMp || player.MaxCp != maxCp;
        player.MaxHp = maxHp;
        player.MaxMp = maxMp;
        player.MaxCp = maxCp;
        if (player.CurHp > maxHp)
            player.CurHp = maxHp; // hp-write: max-vital setup, not incoming damage
        if (player.CurMp > maxMp)
            player.CurMp = maxMp;
        if (player.CurCp > maxCp)
            player.CurCp = maxCp;

        if (changed && fanout && player.Session != null)
        {
            FanoutVitals(player, PlayerVitalsStatus(player));
            SelfUserInfo(player);
        }

        return changed;
    }
}
