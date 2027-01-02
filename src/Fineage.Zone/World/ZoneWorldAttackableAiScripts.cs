using Fineage.Game.Services;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis Interlude C6 <c>L2AttackableAIScript</c> group hooks: <c>Monastery</c>, <c>SeeThroughSilentMove</c>, flee/summon (#1734).
/// </summary>
public sealed partial class ZoneWorld
{
    const int MonasteryDecreaseSpeedSkillId = 4589;
    const int MonasteryDecreaseSpeedSkillLevel = 8;
    const long MonasteryScriptHate = 999;

    /// <summary>aCis NpcString / SystemMessage ids from <c>Monastery.java</c>.</summary>
    static readonly string[] MonasteryChatLines =
    [
        "You cannot carry a weapon without authorization!",
        "$s1, why would you choose the path of darkness?!",
        "$s1! How dare you defy the will of Einhasad!",
    ];

    AttackableAiScriptCatalog? _attackableAiScripts;
    AttackableAiScriptCatalog AttackableAiScripts => _attackableAiScripts ??= AttackableAiScriptCatalog.LoadDefault();

    void ApplyAttackableAiScriptOnRegister(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc || !npc.Attackable || npc.NpcId <= 0)
            return;
        if (AttackableAiScripts.SeeThroughSilentMove(npc.NpcId))
            npc.SeeThroughSilentMove = true;
        if (AttackableAiScripts.MonasteryWeaponGate(npc.NpcId))
            TryMonasteryWeaponGateOnSpawn(npc, NowUnixMs());
    }

    /// <summary>
    /// Mobius/aCis proactive scan for <c>Monastery</c> mobs1: weapon gate only (suppresses template <c>isAggressive</c> scan).
    /// </summary>
    void TryMonasteryWeaponGateScan(
        ZoneEntity npc,
        long now,
        int aggroRange,
        List<ZoneEntity> owned,
        List<ZonePresence> borderCandidates)
    {
        if (!AttackableAiScripts.MonasteryWeaponGate(npc.NpcId))
            return;

        owned.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        foreach (var entity in owned)
        {
            if (entity.InstanceId != npc.InstanceId || entity.Dead || entity.CurHp <= 0)
                continue;
            var credit = CreditOf(entity);
            if (credit.Kind != ZoneEntityKind.Player || credit.Session is not { InWorld: true })
                continue;
            if (!TryMonasteryWeaponGateTarget(npc, credit, aggroRange, now, onSpawnStyleCast: false))
                continue;
            return;
        }

        borderCandidates.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        foreach (var p in borderCandidates)
        {
            if (!p.AggroTarget || p.InstanceId != npc.InstanceId)
                continue;
            if (!_byId.TryGetValue(p.ObjectId, out var live))
                continue;
            if (TryMonasteryWeaponGateTarget(npc, live, aggroRange, now, onSpawnStyleCast: false))
                return;
        }
    }

    void TryMonasteryWeaponGateOnSpawn(ZoneEntity npc, long now)
    {
        if (!AttackableAiScripts.MonasteryWeaponGate(npc.NpcId) || npc.AggroRange <= 0)
            return;
        int range = npc.AggroRange;
        foreach (int id in _aoi.GetVisible(npc.ObjectId))
        {
            if (!_byId.TryGetValue(id, out var entity) || entity.Dead || entity.CurHp <= 0)
                continue;
            var credit = CreditOf(entity);
            if (credit.Kind != ZoneEntityKind.Player)
                continue;
            if (TryMonasteryWeaponGateTarget(npc, credit, range, now, onSpawnStyleCast: true))
                return;
        }
    }

    bool TryMonasteryWeaponGateTarget(
        ZoneEntity npc,
        ZoneEntity player,
        int aggroRange,
        long now,
        bool onSpawnStyleCast)
    {
        if (npc.CurHp <= 0 || AcisAttackableInCombat(npc) || npc.AggroTargetId > 0)
            return false;
        if (!PlayerHasEquippedWeapon(player))
            return false;
        if (!ZoneCombat.WithinProactiveAggroRange(npc.X, npc.Y, npc.Z, player.X, player.Y, player.Z, aggroRange))
            return false;
        if (!CanSeePoint(npc, player.X, player.Y, player.Z))
            return false;
        MonasteryReactToArmedPlayer(npc, player, now, onSpawnStyleCast);
        return true;
    }

    void MonasteryReactToArmedPlayer(ZoneEntity npc, ZoneEntity player, long now, bool onSpawnStyleCast)
    {
        NpcSay(npc, MonasteryChatLines[0], player.Name);
        if (ShouldMonasteryOpenWithDecreaseSpeed(npc.NpcId, onSpawnStyleCast))
        {
            if (TryCastMonasteryDecreaseSpeed(npc, player, now))
                return;
        }

        npc.Running = true;
        FanoutMoveType(npc);
        AddHate(npc, player, hate: MonasteryScriptHate);
    }

    static bool ShouldMonasteryOpenWithDecreaseSpeed(int npcId, bool onSpawnStyleCast) =>
        onSpawnStyleCast
            ? npcId is 22124 or 22126 or 22127
            : npcId is 22124 or 22126;

    bool TryCastMonasteryDecreaseSpeed(ZoneEntity npc, ZoneEntity player, long now)
    {
        if (!_skillCombat.TryGet(MonasteryDecreaseSpeedSkillId, out var combat) || combat == null)
        {
            ZoneLog.Error(
                $"[attackable-ai] Monastery npcId={npc.NpcId} missing skill combat data for {MonasteryDecreaseSpeedSkillId}");
            return false;
        }

        if (!CastNpcAttackSkill(npc, player, new Npcs.NpcAiSkill(MonasteryDecreaseSpeedSkillId, MonasteryDecreaseSpeedSkillLevel), combat, now))
        {
            npc.Running = true;
            FanoutMoveType(npc);
            AddHate(npc, player, hate: MonasteryScriptHate);
        }

        return true;
    }

    /// <summary>aCis <c>Monastery.onSpellFinished</c> after Decrease Speed (4589).</summary>
    void OnMonasterySpellFinished(ZoneEntity npc, ZoneEntity player, int skillId, long now)
    {
        if (skillId != MonasteryDecreaseSpeedSkillId || !AttackableAiScripts.MonasteryWeaponGate(npc.NpcId))
            return;
        npc.Running = true;
        FanoutMoveType(npc);
        AddHate(npc, player, hate: MonasteryScriptHate);
    }

    /// <summary>aCis <c>Monastery.onSkillSee</c> for Guardian of the Holy Land / Beholder of Light on AGGDAMAGE.</summary>
    void TryMonasteryAggDamageSkillSee(ZoneEntity caster, ZoneEntity target, string acisSkillType, long now)
    {
        if (!string.Equals(acisSkillType, "AGGDAMAGE", StringComparison.OrdinalIgnoreCase))
            return;
        if (target.Kind != ZoneEntityKind.Npc || !AttackableAiScripts.MonasteryAggDamageReaction(target.NpcId))
            return;
        var player = CreditOf(caster);
        if (player.Kind != ZoneEntityKind.Player)
            return;

        int msg = Rng(_combatRandom, target).Next(1, 3);
        NpcSay(target, MonasteryChatLines[msg], player.Name);
        target.Running = true;
        FanoutMoveType(target);
        AddHate(target, player, hate: MonasteryScriptHate);
    }

    /// <summary>
    /// Default monster proactive scan: apply aCis playable gates (silent move, monastery weapon-only monks).
    /// </summary>
    bool MonsterProactivePlayerTarget(ZoneEntity npc, ZoneEntity player, int aggroRange)
    {
        if (player.Dead || player.CurHp <= 0)
            return false;
        if (AttackableAiScripts.MonasteryWeaponGate(npc.NpcId))
            return false;
        if (!ZoneCombat.WithinProactiveAggroRange(npc.X, npc.Y, npc.Z, player.X, player.Y, player.Z, aggroRange))
            return false;
        if (!CanSeePoint(npc, player.X, player.Y, player.Z))
            return false;
        if (PlayableSilentMoveBlocksAggro(npc, player))
            return false;
        if (GuardSkipsGmTarget(player))
            return false;
        if (IsRecentFakeDeath(player, NowUnixMs()))
            return false;
        return true;
    }
}