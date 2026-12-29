using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Inventory;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

/// <summary>aCis / Mobius beast soulshot &amp; spiritshot on pets and servitors (owner inventory, summon charge).</summary>
public sealed partial class ZoneWorld
{
    public const int SysMsgPetsUnavailable = 574;
    public const int SysMsgPetUsesItem = 1018;
    public const int SysMsgDeadPetNoShots = 1598;
    public const int SysMsgNotEnoughSpiritshotsForPet = 1700;
    public const int SysMsgNotEnoughSoulshotsForPet = 1701;

    const int BeastSoulVfxSkillId = 2033;
    const int BeastSpiritVfxSkillId = 2008;
    const int BeastBlessedSpiritVfxSkillId = 2009;

    internal static bool IsBeastShot(int itemId) => itemId is 6645 or 6646 or 6647;

    internal static bool IsBeastSoulshot(int itemId) => itemId is 6645;

    internal static bool IsBlessedBeastSpiritshot(int itemId) => itemId is 6647;

    internal bool TryResolveSummonShotNeed(ZoneEntity summon, bool soul, out int need, out string? logKey)
    {
        need = 0;
        logKey = null;
        var st = summon.Summon;
        if (st == null)
            return false;
        if (st.Pet is { } pet)
        {
            int level = summon.Level;
            var row = pet.Template.At(level);
            int c = soul ? row.SsCount : row.SpsCount;
            if (c <= 0)
            {
                ZoneLog.Error($"beast-shot missing pet soulshot count npcId={summon.NpcId} level={level} soul={soul}");
                logKey = $"pet:{summon.NpcId}:lv{level}";
                return false;
            }
            need = c;
            return true;
        }
        if (!NpcMaterializeCatalog.ById.TryGetValue(summon.NpcId, out var npc))
        {
            ZoneLog.Error($"beast-shot missing npc template npcId={summon.NpcId}");
            logKey = $"npc:{summon.NpcId}";
            return false;
        }
        int n = soul ? npc.SsCount : npc.SpsCount;
        if (n <= 0)
        {
            ZoneLog.Error($"beast-shot missing servitor ssCount/spsCount npcId={summon.NpcId} soul={soul}");
            logKey = $"servitor:{summon.NpcId}";
            return false;
        }
        need = n;
        return true;
    }

    bool TryChargeBeastShot(ZoneSession session, ZoneEntity owner, ItemInstance shot, bool quiet, bool manualEnableAuto)
    {
        var t = shot.Template;
        if (!IsBeastShot(t.Id))
            return false;
        bool soul = IsBeastSoulshot(t.Id);
        bool blessed = IsBlessedBeastSpiritshot(t.Id);
        if (!soul && blessed && _olympiadArena.Contains(owner.ObjectId) && _olympiadDisableBlessedSpiritshots)
        {
            if (!quiet)
                ShotNotice(session, OlympiadUseItemMessage, "You cannot use that item in a Grand Olympiad Games match.");
            return false;
        }
        var summon = SummonOf(owner);
        if (summon == null)
        {
            if (!quiet)
                ShotNotice(session, SysMsgPetsUnavailable, "Pets and servitors are not available at this time.");
            return false;
        }
        if (summon.Dead || summon.CurHp <= 0)
        {
            if (!quiet)
                ShotNotice(session, SysMsgDeadPetNoShots, "Soulshots and spiritshots are not available for a dead pet or servitor.");
            return false;
        }
        if (!TryResolveSummonShotNeed(summon, soul, out int need, out _))
            return false;
        if (soul)
        {
            if (summon.SoulshotCharged)
                return false;
        }
        else
        {
            int cur = summon.SpiritshotCharge;
            if (cur == BlessedSpiritCharge && !blessed)
                return false;
            if (cur == BlessedSpiritCharge || (cur == SpiritCharge && !blessed))
                return false;
        }

        int have = owner.Inventory!.FindByItemId(shot.ItemId)?.Count ?? 0;
        if (have < need)
            return HandleBeastShotShortage(session, owner, shot, soul, quiet);

        ItemInstance? stack = null;
        bool removed = false;
        bool charged = false;
        RecordBagChange(
            owner,
            LedgerTxKind.Consume,
            Consumed,
            () =>
            {
                charged = owner.Inventory.TryConsume(shot.ItemId, need, out stack, out removed) && stack != null;
                return shot.ItemId;
            },
            id => id);
        if (!charged || stack == null)
            return HandleBeastShotShortage(session, owner, shot, soul, quiet);

        if (soul)
            summon.SoulshotCharged = true;
        else
            summon.SpiritshotCharge = blessed ? BlessedSpiritCharge : SpiritCharge;

        ShotNotice(session, SysMsgPetUsesItem, $"Pet uses {t.Name}.");
        FanoutBeastShotVfx(summon, soul, blessed);
        SaveInventory(session, owner.Inventory);
        return true;
    }

    bool HandleBeastShotShortage(ZoneSession session, ZoneEntity owner, ItemInstance shot, bool soul, bool quiet)
    {
        int itemId = shot.ItemId;
        bool autoOn = owner.AutoShots.Contains(itemId);
        if (!quiet && !autoOn)
        {
            ShotNotice(session, soul ? SysMsgNotEnoughSoulshotsForPet : SysMsgNotEnoughSpiritshotsForPet,
                soul ? "You do not have enough soulshots needed for a pet/servitor." : "You do not have enough spiritshots needed for a pet/servitor.");
            return false;
        }
        if (autoOn)
            DisableBeastAutoShot(session, owner, itemId, shot.Template.Name, notify: true);
        return false;
    }

    void DisableBeastAutoShot(ZoneSession session, ZoneEntity owner, int itemId, string name, bool notify)
    {
        if (!owner.AutoShots.Remove(itemId))
            return;
        NetBridge?.FanoutAutoSoulShot([owner.ObjectId], itemId, false);
        if (notify)
            ShotNotice(session, SysMsgAutoShotOff, $"The automatic use of {name} has been deactivated.");
    }

    void FanoutBeastShotVfx(ZoneEntity summon, bool soul, bool blessed)
    {
        int skill = soul ? BeastSoulVfxSkillId : blessed ? BeastBlessedSpiritVfxSkillId : BeastSpiritVfxSkillId;
        var netWatchers = NetWatchersOf(summon);
        if (netWatchers is not { Count: > 0 })
            return;
        NetBridge?.FanoutMagicSkillUse(netWatchers, new MagicSkillUseMsg
        {
            CasterObjectId = summon.ObjectId,
            CasterPos = summon.ToWorldPoint(),
            TargetObjectId = summon.ObjectId,
            TargetPos = summon.ToWorldPoint(),
            SkillId = skill,
            SkillLevel = 1,
            HitTimeMs = 0,
            CastTimeMs = 0
        });
    }

    void RechargeBeastShots(ZoneEntity owner, bool physical, bool magic) =>
        AtBarrier(() => RechargeBeastShotsCore(owner, physical, magic));

    void RechargeBeastShotsCore(ZoneEntity owner, bool physical, bool magic)
    {
        if (owner.Session == null || owner.Inventory == null || SummonOf(owner) == null)
            return;
        foreach (int itemId in owner.AutoShots.ToList())
        {
            if (!IsBeastShot(itemId))
                continue;
            var stack = owner.Inventory.FindByItemId(itemId);
            if (stack == null)
            {
                owner.AutoShots.Remove(itemId);
                continue;
            }
            bool soul = IsBeastSoulshot(itemId);
            if (soul && !physical)
                continue;
            if (!soul && !magic)
                continue;
            TryChargeBeastShot(owner.Session, owner, stack, quiet: true, manualEnableAuto: false);
        }
    }

    internal void DisableAllBeastAutoShots(ZoneEntity owner)
    {
        if (owner.Session is not { } session || owner.Inventory == null)
            return;
        foreach (int itemId in owner.AutoShots.ToList())
        {
            if (!IsBeastShot(itemId))
                continue;
            var name = owner.Inventory.FindByItemId(itemId)?.Template.Name ?? "";
            DisableBeastAutoShot(session, owner, itemId, name, notify: true);
        }
        if (SummonOf(owner) is { } s)
        {
            s.SoulshotCharged = false;
            s.SpiritshotCharge = 0;
        }
    }

    internal void BeginSummonCastShots(ZoneEntity summon)
    {
        if (summon.Summon is not { } st)
            return;
        st.CastSpiritshot = summon.SpiritshotCharge;
        st.EffectSoulshot = false;
        st.EffectSpiritshot = 0;
        st.CastShotsSpent = false;
    }

    internal void CaptureSummonEffectShots(ZoneEntity summon)
    {
        if (summon.Summon is not { } st)
            return;
        if (st.CastShotsSpent)
            return;
        st.EffectSoulshot = summon.SoulshotCharged;
        st.EffectSpiritshot = summon.SpiritshotCharge;
    }

    internal void CommitSummonCastShots(ZoneEntity summon, SkillCombatData? combat = null, SkillDefinition? spiritTemplate = null)
    {
        if (summon.Summon is not { } st || st.CastShotsSpent)
            return;
        SkillDefinition? template = spiritTemplate;
        if (template == null && combat != null)
            template = _game.Skills.Find(combat.SkillId);
        bool soul = combat?.IsPhysical == true && st.EffectSoulshot;
        bool spirit = st.EffectSpiritshot > 0 && (
            (combat != null && !combat.IsPhysical) ||
            (template != null && ConsumesSpiritshotOnEffect(template)));
        if (!soul && !spirit)
            return;
        st.CastShotsSpent = true;
        if (soul)
            summon.SoulshotCharged = false;
        if (spirit)
            summon.SpiritshotCharge = 0;
        if (OwnerOf(summon) is { } owner)
            RechargeBeastShots(owner, physical: soul, magic: spirit);
    }

    ZoneCombat.SkillCastTimes SummonSkillCastTimes(ZoneEntity summon, int skillId, int level)
    {
        var template = _game.Skills.Require(skillId);
        if (template.MagicType == 2)
            return ZoneCombat.UnscaledSkillCast(template.HitTimeMsAt(level), template.CoolTimeMsAt(level));
        bool magic = template.MagicType == 1;
        bool spiritAtStart = magic && summon.Summon is { } st && st.CastSpiritshot > 0;
        return ZoneCombat.AcisPlayerSkillCastTimes(
            template.HitTimeMsAt(level),
            template.CoolTimeMsAt(level),
            magic,
            NpcMAtkSpd(summon),
            NpcPAtkSpd(summon),
            spiritshotChargedAtCastStart: spiritAtStart,
            staticHitTime: template.StaticHitTime,
            effectWhileCasting: false);
    }

    /// <summary>Validate beast auto-enable before AutoShots.Add / ExAutoSoulShot. Returns a user-facing error or null.</summary>
    string? ValidateBeastAutoEnable(ZoneSession session, ZoneEntity owner, ItemInstance stack)
    {
        bool soul = IsBeastSoulshot(stack.ItemId);
        if (!soul && IsBlessedBeastSpiritshot(stack.ItemId) &&
            _olympiadArena.Contains(owner.ObjectId) && _olympiadDisableBlessedSpiritshots)
        {
            ShotNotice(session, OlympiadUseItemMessage, "You cannot use that item in a Grand Olympiad Games match.");
            return "olympiad";
        }
        var summon = SummonOf(owner);
        if (summon == null)
        {
            ShotNotice(session, SysMsgPetsUnavailable, "Pets and servitors are not available at this time.");
            return "no-summon";
        }
        if (!TryResolveSummonShotNeed(summon, soul, out int need, out _))
        {
            ShotNotice(session, soul ? SysMsgNotEnoughSoulshotsForPet : SysMsgNotEnoughSpiritshotsForPet,
                soul ? "You do not have enough soulshots needed for a pet/servitor." : "You do not have enough spiritshots needed for a pet/servitor.");
            return "short";
        }
        int have = owner.Inventory!.FindByItemId(stack.ItemId)?.Count ?? 0;
        if (have < need)
        {
            ShotNotice(session, soul ? SysMsgNotEnoughSoulshotsForPet : SysMsgNotEnoughSpiritshotsForPet,
                soul ? "You do not have enough soulshots needed for a pet/servitor." : "You do not have enough spiritshots needed for a pet/servitor.");
            return "short";
        }
        return null;
    }
}