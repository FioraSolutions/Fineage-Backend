using Fineage.Game.Services;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>aCis <c>PolymorphingOnAttack</c>, <c>PolymorphingAngel</c>, <c>Splendor</c> (#1734 PR3).</summary>
public sealed partial class ZoneWorld
{
    const long PolymorphOnAttackHate = 200;
    const long SplendorScriptHate = 999;

    /// <summary>aCis <c>Splendor.AlwaysSpawn</c> — one clone wave per Wailing of Splendor life cycle.</summary>
    bool _splendorCloneArmed;

    /// <returns><c>true</c> when the victim was script-despawned and must not receive further combat bookkeeping.</returns>
    bool TryPolymorphingOnAttack(ZoneEntity npc, ZoneEntity attacker, ZoneEntity credit)
    {
        if (!AttackableAiScripts.TryPolymorphOnAttack(npc.NpcId, out var def) || npc.CurHp <= 0)
            return false;
        if (npc.MaxHp <= 0)
            return false;
        double hpPercent = npc.CurHp * 100.0 / npc.MaxHp;
        if (hpPercent > def.HpThresholdPercent)
            return false;
        var rng = Rng(_combatRandom, npc);
        if (rng.Next(100) >= def.ChancePercent)
            return false;

        if (def.ChatLineGroupIndex >= 0 &&
            AttackableAiScripts.TryPolymorphOnAttackChatLine(def.ChatLineGroupIndex, rng, out var line))
            NpcSay(npc, line, credit.Name);

        if (SpawnAttackableAiScriptMob(npc, def.NextNpcId, randomOffset: true) is not { } replacement)
            return false;
        ScriptForceAttack(replacement, attacker, PolymorphOnAttackHate);
        ScriptDespawnReplacedNpc(npc);
        return true;
    }

    /// <returns><c>true</c> when the victim was script-despawned.</returns>
    bool TrySplendorTransform(ZoneEntity npc, ZoneEntity attacker, ZoneEntity credit)
    {
        if (!AttackableAiScripts.TrySplendorTransform(npc.NpcId, out var def) || npc.CurHp <= 0)
            return false;
        if (Rng(_combatRandom, npc).Next(100) > def.ChancePercent)
            return false;

        if (def.SpawnMode == SplendorSpawnMode.Clone)
        {
            if (_splendorCloneArmed)
                return false;
            _splendorCloneArmed = true;
            if (SpawnAttackableAiScriptMob(npc, def.NextNpcId, randomOffset: false) is not { } clone)
                return false;
            ScriptForceAttack(clone, attacker, SplendorScriptHate);
            return false;
        }

        if (SpawnAttackableAiScriptMob(npc, def.NextNpcId, randomOffset: false) is not { } replacement)
            return false;
        ScriptForceAttack(replacement, attacker, SplendorScriptHate);
        ScriptDespawnReplacedNpc(npc);
        return true;
    }

    void TryPolymorphingAngelOnDeath(ZoneEntity npc, ZoneEntity? killer)
    {
        if (!AttackableAiScripts.TryPolymorphAngel(npc.NpcId, out int angelNpcId))
            return;
        ZoneEntity? credit = killer is not null ? CreditOf(killer) : null;
        if (SpawnAttackableAiScriptMob(npc, angelNpcId, randomOffset: false) is not { } angel)
            return;
        if (credit is { Kind: ZoneEntityKind.Player })
            ScriptForceAttack(angel, credit, PolymorphOnAttackHate);
    }

    void TrySplendorOnDeath(ZoneEntity npc)
    {
        if (!AttackableAiScripts.TrySplendorTransform(npc.NpcId, out var def))
            return;
        if (def.SpawnMode == SplendorSpawnMode.Clone)
            _splendorCloneArmed = false;
    }

    void ScriptForceAttack(ZoneEntity npc, ZoneEntity attacker, long hate)
    {
        npc.Running = true;
        FanoutMoveType(npc);
        AddHate(npc, attacker, hate: hate);
    }

    ZoneEntity? SpawnAttackableAiScriptMob(ZoneEntity anchor, int npcId, bool randomOffset)
    {
        var template = NpcCatalog.LoadDefault().Get(npcId);
        int x = anchor.X;
        int y = anchor.Y;
        int z = anchor.Z;
        if (randomOffset)
        {
            var rng = Rng(_spawnRandom, anchor);
            double angle = rng.NextDouble() * Math.PI * 2;
            int dist = 40 + rng.Next(0, 41);
            x += (int)(Math.Cos(angle) * dist);
            y += (int)(Math.Sin(angle) * dist);
        }

        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);

        int objectId = AllocateQuestNpcObjectId();
        var def = SpawnCatalog.FromTemplate(objectId, template, x, y, z, anchor.Heading);
        var entity = BuildNpcPawn(def);
        entity.InstanceId = anchor.InstanceId;
        entity.HomeSet = true;
        entity.HomeX = x;
        entity.HomeY = y;
        entity.HomeZ = z;
        RegisterNpcPawn(entity);
        FanoutNewNpc(entity);
        return entity;
    }

    /// <summary>aCis <c>npc.deleteMe()</c> on polymorph: no death rewards; respawn timer via spawn slot only.</summary>
    void ScriptDespawnReplacedNpc(ZoneEntity npc)
    {
        AbortAttack(npc, "attackable-ai-script-replace");
        npc.HateList.Clear();
        SetAggroTarget(npc, 0);
        npc.Chasing = false;
        DespawnNpc(npc);
    }
}