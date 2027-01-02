using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>aCis Interlude C6 <c>FeedableBeasts</c> (#1734 PR6).</summary>
public sealed partial class ZoneWorld
{
    const long FeedableBeastScriptHate = 99_999;
    const int FeedableMadCowDelayMs = 10_000;

    static readonly SocialActionId FeedableBeastEatSocial = SocialActionId.Greeting;

    readonly Dictionary<int, int> _feedableBeastFeederByNpcObjectId = [];
    readonly List<FeedableMadCowTimer> _feedableMadCowTimers = [];

    FeedableBeastsCatalog? _feedableBeasts;
    FeedableBeastsCatalog FeedableBeasts => _feedableBeasts ??= FeedableBeastsCatalog.LoadDefault();

    readonly record struct FeedableMadCowTimer(int BeastObjectId, int FeederObjectId, int MadCowNpcId, long DueUnixMs);

    /// <summary>
    /// aCis <c>FeedableBeasts.onSkillSee</c> when spice skills target a feedable beast. Returns true when handled.
    /// </summary>
    internal bool TryFeedableBeastsOnSkillSee(
        ZoneEntity caster,
        ZoneEntity target,
        int skillId,
        long now,
        bool? forceGrowthSuccess = null,
        int? tameBranchRoll = null,
        int? madCowRoll = null)
    {
        if (caster.Kind != ZoneEntityKind.Player || caster.Session == null)
            return false;
        if (!FeedableBeasts.IsSpiceSkill(skillId))
            return false;
        if (target.Kind != ZoneEntityKind.Npc || target.Dead || target.CurHp <= 0)
            return false;
        if (!FeedableBeasts.IsFeedableBeast(target.NpcId))
            return false;

        int spiceItemId = FeedableBeasts.SpiceItemIdForSkill(skillId);
        if (spiceItemId == 0)
            return false;

        if (FeedableBeasts.IsTamedBeast(target.NpcId))
        {
            TryFeedableTamedBeastOnSpice(caster, target, skillId, now);
            return true;
        }

        int growthLevel = 3;
        if (FeedableBeasts.TryGetGrowth(target.NpcId, out var growthDef))
            growthLevel = growthDef.GrowthLevel;

        if (growthLevel == 0 && _feedableBeastFeederByNpcObjectId.ContainsKey(target.ObjectId))
            return true;

        _feedableBeastFeederByNpcObjectId[target.ObjectId] = caster.ObjectId;
        BroadcastSocial(target, FeedableBeastEatSocial);

        if (!FeedableBeasts.TryGetGrowth(target.NpcId, out growthDef))
            return true;

        if (!growthDef.AcceptsSpice(spiceItemId, FeedableBeasts, out var food) || food == null)
            return true;

        var rng = Rng(_combatRandom, target);
        if (rng.Next(20) == 0 && FeedableBeasts.TryGrowthChatLine(growthLevel, rng, out var chat))
            NpcSay(target, chat, caster.Name);

        if (growthLevel > 0 &&
            (!_feedableBeastFeederByNpcObjectId.TryGetValue(target.ObjectId, out int owner) ||
             owner != caster.ObjectId))
            return true;

        bool grow = forceGrowthSuccess ?? rng.Next(100) < growthDef.GrowthChancePercent;
        if (!grow)
            return true;

        int nextNpcId = ResolveFeedableNextNpcId(
            food, growthLevel, ZoneCombat.IsMageClass(caster.ClassId), rng, tameBranchRoll, madCowRoll);
        if (nextNpcId <= 0)
            return true;

        SpawnFeedableBeastSuccessor(target, caster, nextNpcId, spiceItemId, now, rng);
        return true;
    }

    void TryFeedableTamedBeastOnSpice(ZoneEntity caster, ZoneEntity beast, int skillId, long now)
    {
        if (beast.Summon?.OwnerObjectId != caster.ObjectId)
            return;
        int expectedSkill = FeedableBeasts.GoldenSpiceSkillId;
        if (beast.Summon.UpkeepItemId == FeedableBeasts.CrystalSpiceItemId)
            expectedSkill = FeedableBeasts.CrystalSpiceSkillId;
        else if (beast.Summon.UpkeepItemId == FeedableBeasts.GoldenSpiceItemId)
            expectedSkill = FeedableBeasts.GoldenSpiceSkillId;

        if (skillId != expectedSkill)
            return;

        beast.Summon.UpkeepRemainingMs = beast.Summon.UpkeepIntervalMs;
        BroadcastSocial(beast, FeedableBeastEatSocial);
        var rng = Rng(_combatRandom, beast);
        if (FeedableBeasts.TryTamedChatLine(rng, out var line))
            NpcSay(beast, line, caster.Name);
    }

    static int ResolveFeedableNextNpcId(
        FeedableBeastFoodDef food,
        int growthLevel,
        bool feederIsMage,
        Random rng,
        int? tameBranchRoll,
        int? madCowRoll)
    {
        if (food.Mode == FeedableBeastFoodMode.RandomPool)
            return food.PickNextNpcId(growthLevel, feederIsMage, rng);

        int tameRoll = tameBranchRoll ?? rng.Next(2);
        if (tameRoll == 0)
            return feederIsMage ? food.TamedMageNpcId : food.TamedFighterNpcId;

        int madCow = madCowRoll ?? rng.Next(5);
        return madCow == 0 ? food.WildMadCowNpcId : food.WildNormalNpcId;
    }

    void SpawnFeedableBeastSuccessor(
        ZoneEntity oldBeast,
        ZoneEntity feeder,
        int nextNpcId,
        int spiceItemId,
        long now,
        Random rng)
    {
        ClearFeedableBeastFeedInfo(oldBeast.ObjectId, feeder.ObjectId);

        int x = oldBeast.X;
        int y = oldBeast.Y;
        int z = oldBeast.Z;
        int heading = oldBeast.Heading;
        int instanceId = oldBeast.InstanceId;
        ScriptDespawnReplacedNpc(oldBeast);

        if (FeedableBeasts.IsTamedBeast(nextNpcId))
        {
            DespawnPlayerTamedBeasts(feeder);
            if (SpawnFeedableTamedBeast(feeder, nextNpcId, spiceItemId, x, y, z, heading, instanceId, now, rng) is null)
                ZoneLog.Error($"[attackable-ai] FeedableBeasts failed to spawn tamed beast npcId={nextNpcId}");
            return;
        }

        if (SpawnAttackableAiScriptMobAt(nextNpcId, x, y, z, heading, instanceId) is not { } next)
        {
            ZoneLog.Error($"[attackable-ai] FeedableBeasts failed to spawn npcId={nextNpcId}");
            return;
        }

        _feedableBeastFeederByNpcObjectId[next.ObjectId] = feeder.ObjectId;
        ScriptForceAttack(next, feeder, FeedableBeastScriptHate);

        if (FeedableBeasts.MadCowPolymorph.ContainsKey(nextNpcId))
            _feedableMadCowTimers.Add(new FeedableMadCowTimer(
                next.ObjectId, feeder.ObjectId, nextNpcId, now + FeedableMadCowDelayMs));
    }

    ZoneEntity? SpawnFeedableTamedBeast(
        ZoneEntity owner,
        int npcId,
        int spiceItemId,
        int x,
        int y,
        int z,
        int heading,
        int instanceId,
        long now,
        Random rng)
    {
        if (SpawnAttackableAiScriptMobAt(npcId, x, y, z, heading, instanceId) is not { } beast)
            return null;

        beast.Summon = new SummonState
        {
            OwnerObjectId = owner.ObjectId,
            Kind = SummonKindNet.Servitor,
            Following = true,
            StartFollow = true,
            UpkeepItemId = spiceItemId,
            UpkeepCount = 1,
            UpkeepIntervalMs = 60_000,
            UpkeepRemainingMs = 60_000,
            LifeTotalMs = long.MaxValue / 2,
            LifeRemainingMs = long.MaxValue / 2,
            NextLifeTickMs = now + 5_000,
        };
        owner.TamedBeastObjectId = beast.ObjectId;
        beast.HateList.Clear();
        SetAggroTarget(beast, 0);
        beast.Chasing = false;
        beast.Running = true;
        FanoutMoveType(beast);

        if (rng.Next(20) == 0 && FeedableBeasts.TryTamedChatLine(rng, out var line))
            NpcSay(beast, line, owner.Name);

        return beast;
    }

    ZoneEntity? SpawnAttackableAiScriptMobAt(int npcId, int x, int y, int z, int heading, int instanceId)
    {
        var template = NpcCatalog.LoadDefault().Get(npcId);
        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);
        int objectId = AllocateQuestNpcObjectId();
        var def = SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading);
        var entity = BuildNpcPawn(def);
        entity.InstanceId = instanceId;
        entity.HomeSet = true;
        entity.HomeX = x;
        entity.HomeY = y;
        entity.HomeZ = z;
        RegisterNpcPawn(entity);
        FanoutNewNpc(entity);
        return entity;
    }

    void DespawnPlayerTamedBeasts(ZoneEntity owner)
    {
        if (owner.TamedBeastObjectId > 0 &&
            _byId.TryGetValue(owner.TamedBeastObjectId, out var existing) &&
            existing.Summon?.OwnerObjectId == owner.ObjectId)
        {
            ClearFeedableBeastFeedInfo(existing.ObjectId, owner.ObjectId);
            ScriptDespawnReplacedNpc(existing);
        }

        owner.TamedBeastObjectId = 0;
    }

    void ClearFeedableBeastFeedInfo(int beastObjectId, int feederObjectId)
    {
        if (_feedableBeastFeederByNpcObjectId.TryGetValue(beastObjectId, out int recorded) &&
            recorded == feederObjectId)
            _feedableBeastFeederByNpcObjectId.Remove(beastObjectId);
    }

    void TryFeedableBeastsOnNpcRemoved(ZoneEntity npc)
    {
        if (_feedableBeastFeederByNpcObjectId.Remove(npc.ObjectId, out int feederId) && feederId > 0 &&
            _byId.TryGetValue(feederId, out var feeder) && feeder.TamedBeastObjectId == npc.ObjectId)
            feeder.TamedBeastObjectId = 0;

        for (int i = _feedableMadCowTimers.Count - 1; i >= 0; i--)
        {
            if (_feedableMadCowTimers[i].BeastObjectId == npc.ObjectId)
                _feedableMadCowTimers.RemoveAt(i);
        }
    }

    void TickFeedableMadCowTimers(long now)
    {
        if (_feedableMadCowTimers.Count == 0)
            return;
        for (int i = _feedableMadCowTimers.Count - 1; i >= 0; i--)
        {
            var timer = _feedableMadCowTimers[i];
            if (timer.DueUnixMs > now)
                continue;
            _feedableMadCowTimers.RemoveAt(i);
            if (!_byId.TryGetValue(timer.BeastObjectId, out var madCow) || madCow.CurHp <= 0)
                continue;
            if (!_byId.TryGetValue(timer.FeederObjectId, out var feeder) || feeder.Kind != ZoneEntityKind.Player)
                continue;
            if (madCow.NpcId != timer.MadCowNpcId)
                continue;
            if (!FeedableBeasts.MadCowPolymorph.TryGetValue(timer.MadCowNpcId, out int replacementId))
                continue;

            ClearFeedableBeastFeedInfo(madCow.ObjectId, feeder.ObjectId);
            int x = madCow.X;
            int y = madCow.Y;
            int z = madCow.Z;
            int heading = madCow.Heading;
            int instanceId = madCow.InstanceId;
            ScriptDespawnReplacedNpc(madCow);
            if (SpawnAttackableAiScriptMobAt(replacementId, x, y, z, heading, instanceId) is not { } next)
                continue;
            _feedableBeastFeederByNpcObjectId[next.ObjectId] = feeder.ObjectId;
            ScriptForceAttack(next, feeder, FeedableBeastScriptHate);
        }
    }

    /// <summary>Test hook: spice skill landed on a feedable beast (items already spent).</summary>
    internal void ApplyFeedableBeastsOnSkillSeeOnStep(
        ZoneEntity caster,
        ZoneEntity target,
        int skillId,
        bool? forceGrowthSuccess = null,
        int? tameBranchRoll = null,
        int? madCowRoll = null)
    {
        using (_affinity.Step())
            TryFeedableBeastsOnSkillSee(caster, target, skillId, NowUnixMs(), forceGrowthSuccess, tameBranchRoll, madCowRoll);
    }
}