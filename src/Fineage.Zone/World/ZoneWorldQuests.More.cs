using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Rewards;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{

    /// <summary>
    /// Mobius quest <c>addSpawn(npcId, npc, randomOffset, …)</c> + <c>addAttackDesire</c>:
    /// materialize near the dialog NPC and put hate on the player. No respawn slot — death removes them.
    /// </summary>
    void ApplyQuestSpawns(ZoneEntity player, ZoneEntity anchor, IReadOnlyList<int> npcIds)
    {
        foreach (int npcId in npcIds)
        {
            // Mobius randomOffset around the talking NPC (~40–80 units).
            var spawnRng = Rng(_spawnRandom, player);
            double angle = spawnRng.NextDouble() * Math.PI * 2;
            int dist = 40 + spawnRng.Next(0, 41);
            int x = anchor.X + (int)(Math.Cos(angle) * dist);
            int y = anchor.Y + (int)(Math.Sin(angle) * dist);
            SpawnQuestNpc(player, npcId, x, y, anchor.Z, anchor.InstanceId, anchor.Heading);
        }
    }

    /// <summary>
    /// One quest spawn. Monsters come in hating the player; quest folk (Mobius chests, spirits, messengers raised
    /// by a step) stay peaceful and talkable.
    /// </summary>
    ZoneEntity? SpawnQuestNpc(ZoneEntity player, int npcId, int x, int y, int z, int instanceId, int heading, QuestSummon? summon = null)
    {
        var templates = NpcCatalog.LoadDefault();
        var template = templates.Get(npcId);

        // A quest-summoned raid boss (Ashutar, Nastron, …) exists once: another summon while it lives does nothing.
        if (string.Equals(template.Type, "RaidBoss", StringComparison.Ordinal) &&
            _byId.Values.Any(e => e.Kind == ZoneEntityKind.Npc && e.NpcId == npcId && !e.Dead && e.CurHp > 0))
            return null;

        int objectId = AllocateQuestNpcObjectId();
        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);
        bool hostile = template.Attackable;
        // Mobius addSpawn: the raised NPC is the datapack template plus the quest's own aggression, so it goes through
        // the same builder as every other pawn instead of a hand-copied subset of the stats.
        var def = SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading);
        def = def with { Aggressive = hostile, AggroRange = Math.Max(template.AggroRange, 1000) };
        var entity = BuildNpcPawn(def);
        entity.InstanceId = instanceId;
        entity.HomeSet = true;
        entity.HomeX = x;
        entity.HomeY = y;
        entity.HomeZ = z;
        RegisterNpcPawn(entity);
        if (hostile)
            AddHate(entity, player, hate: 100);
        TrackQuestSpawn(entity, player, summon);
        FanoutNewNpc(entity);
        return entity;
    }

    int AllocateQuestNpcObjectId()
    {
        for (int id = NpcObjectIdAllocator.ExclusiveEnd - 1; id >= NpcObjectIdAllocator.First; id--)
        {
            if (_byId.ContainsKey(id) || _spawnSlots.ContainsKey(id))
                continue;
            return id;
        }

        throw new InvalidOperationException("NPC object id range is exhausted for quest spawns.");
    }

    /// <summary>Test hook: place a talk NPC and run <c>spawn_npc</c> outcomes near it.</summary>
    internal int SpawnQuestNpcNear(ZoneEntity player, int anchorNpcId, int x, int y, int z, IReadOnlyList<int> spawnNpcIds)
    {
        using (_affinity.Step())
        {
            int anchorId = AllocateQuestNpcObjectId();
            var anchor = BuildNpcPawn(SpawnCatalog.FromTemplate(anchorId, NpcCatalog.LoadDefault().Get(anchorNpcId),
                x, y, z, 0, name: "QuestAnchor", attackable: false));
            RegisterNpcPawn(anchor);
            ApplyQuestSpawns(player, anchor, spawnNpcIds);
            return anchorId;
        }
    }

    /// <summary>Test hook: count live NPCs with the given template id.</summary>
    internal int CountNpcByTemplate(int npcId)
    {
        using (_affinity.Step())
            return _byId.Values.Count(e => e.Kind == ZoneEntityKind.Npc && e.NpcId == npcId && e.CurHp > 0);
    }

    /// <summary>Test hook: first live NPC with the given template id.</summary>
    internal ZoneEntity? FindNpcByTemplate(int npcId)
    {
        using (_affinity.Step())
            return _byId.Values.FirstOrDefault(e => e.Kind == ZoneEntityKind.Npc && e.NpcId == npcId && e.CurHp > 0);
    }

    /// <summary>
    /// Mobius <c>PlayerStat.addExpAndSp</c>: one <c>updateUserInfo</c> after karma/exp; peer <c>CharInfo</c> only when karma hits 0.
    /// </summary>
    bool ApplyExpSpAndNotifyPlayer(ZoneEntity player, long exp, int sp)
    {
        if (exp == 0 && sp == 0)
            return false;

        int karmaBefore = player.Karma;
        bool levelled = ApplyExpSp(player, exp, sp);
        // Mobius: one updateUserInfo after addExpAndSp; addLevel's UserInfo subs for it when we level.
        if (player.Session != null && !levelled)
            SelfUserInfo(player);
        if (karmaBefore > 0 && player.Karma == 0)
            FanoutCharInfoPeers(player);
        return levelled;
    }

    /// <summary>
    /// Mobius <c>PlayerStat.addExpAndSp</c> → <c>addExp</c> → <c>addLevel</c>: rolls the exp counter, and when it crosses
    /// a row also raises level, refreshes max HP/MP and refills them. Returns true on a level gain so the caller can run
    /// <see cref="ApplyLevelUp"/> (rewardSkills, penalties, packets).
    /// </summary>
    bool ApplyExpSp(ZoneEntity player, long exp, int sp)
    {
        if (exp == 0 && sp == 0)
            return false;

        int levelBefore = player.Level;

        var table = _game.Classes?.Experience;
        if (table == null)
        {
            if (exp > 0)
                player.Exp = exp > long.MaxValue - player.Exp ? long.MaxValue : player.Exp + exp;
            if (sp > 0)
                player.Sp = sp > int.MaxValue - player.Sp ? int.MaxValue : player.Sp + sp;
        }
        else
        {
            int previous = player.Level;
            var progress = table.Add(player.Exp, player.Level, player.Sp, exp, sp);
            player.Exp = progress.Exp;
            player.Sp = progress.Sp;
            if (progress.Level == previous || _game.Classes == null ||
                !_game.Classes.TryGet(player.ClassId, out var template) || template == null)
            {
                player.Level = progress.Level;
            }
            else
            {
                player.Level = progress.Level;
                // Shared maxima path, then Mobius level-gain refill (addLevel refills HP/MP/CP).
                RefreshPlayerMaxima(player, fanout: false);
                player.CurHp = player.MaxHp;
                player.CurMp = player.MaxMp;
                player.CurCp = player.MaxCp;
            }
        }

        // Mobius PlayerStat.addExp: decreaseKarma after super.addExp; PlayableStat.addExp returns true at max-level cap.
        if (exp > 0)
            DecreaseKarmaByGainedExp(player, exp);

        return player.Level != levelBefore;
    }

}
