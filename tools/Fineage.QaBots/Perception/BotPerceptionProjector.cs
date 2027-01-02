using System.Text.RegularExpressions;
using Fineage.LoadTest.Bot;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Perception;

public static class BotPerceptionProjector
{
    const int MaxNpcs = 5;
    const int MaxMobGroups = 5;
    const int MaxFailures = 5;
    static readonly Regex IpLike = new(
        @"\b\d{1,3}(?:\.\d{1,3}){3}\b|\b[0-9a-fA-F:]{6,}\b",
        RegexOptions.Compiled);

    public static BotPerceptionSnapshot Project(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        string why,
        string? plan = null)
    {
        int shotItemId = QaShotSupply.ResolveAutoShotItemId(
            snap,
            new QaAutonomousBrainConfig { ShotItemId = ctx.CurrentStep?.ShotItemId ?? 1835 });
        var shotConfig = new QaAutonomousBrainConfig { ShotItemId = shotItemId };
        int shots = QaShotSupply.CountShotStack(snap, shotConfig);
        string state = snap.CurHp <= 0 && snap.MaxHp > 0
            ? "dead"
            : ctx.AutonomousState.IsResting
                ? "sit"
                : "stand";

        var ground = ResolveGround(snap, ctx);
        string region = ground.StarterVillage;
        string area = ground.Label;
        bool indoorHall = snap.Z is >= -3116 and <= -3090
            && snap.X is >= -71450 and <= -71300
            && snap.Y is >= 258220 and <= 258400;
        string kind = indoorHall ? "indoor" : "outdoor";
        string? exit = kind == "indoor" ? "starter_temple_exit" : null;
        var tracker = ctx.Bot.ObservationLog.Tracker;

        return new BotPerceptionSnapshot
        {
            Id = ctx.RunId.Length > 0 ? $"{ctx.RunId}-b{ctx.Bot.BotId}" : $"bot-{ctx.Bot.BotId}",
            Why = Sanitize(why),
            Self = new PerceptionSelf(
                snap.Level,
                snap.ClassId,
                Pct(snap.CurHp, snap.MaxHp),
                Pct(snap.CurMp, snap.MaxMp),
                state,
                WeaponLabel(snap),
                snap.Inventory.Adena,
                BagPct(snap),
                BagPct(snap),
                shots),
            Place = new PerceptionPlace(region, area, kind, exit),
            Npcs = ProjectNpcs(tracker, snap, MaxNpcs),
            Mobs = ProjectMobs(tracker, snap, MaxMobGroups),
            Loot = ProjectLoot(ctx.Bot, snap),
            Quests = ProjectQuests(snap),
            Grounds = ProjectGrounds(snap, ctx),
            Places = [region, area],
            Plan = Sanitize(plan ?? ctx.AutonomousState.LastMode?.ToString() ?? "autonomous"),
            Last10Min = ProjectLast10(ctx, snap),
            Failures = ProjectFailures(ctx, MaxFailures),
        };
    }

    static HuntingGround ResolveGround(QaWorldSnapshot snap, QaBehaviorContext ctx)
    {
        string? id = ctx.AutonomousState.CurrentGroundId
            ?? ctx.CurrentStep?.HuntingGroundId
            ?? ctx.Scenario.HuntingGroundId;
        return HuntingGroundSelector.SelectNearestForPosition(snap.X, snap.Y, snap.Z, snap.Level, id);
    }

    static List<PerceptionNpc> ProjectNpcs(BotObservationLog.EntityTracker tracker, QaWorldSnapshot snap, int cap)
    {
        var rows = new List<(int Dist, PerceptionNpc Row)>();
        foreach (var (_, entity) in tracker.Entities)
        {
            if (entity.Attackable)
                continue;
            if (entity.TemplateId <= 0)
                continue;
            int dist = Dist(snap, entity.X, entity.Y);
            rows.Add((dist, new PerceptionNpc(
                $"npc:{entity.ObjectId}",
                entity.TemplateId,
                "folk",
                dist)));
        }

        return rows.OrderBy(r => r.Dist).Take(cap).Select(r => r.Row).ToList();
    }

    static List<PerceptionMobGroup> ProjectMobs(BotObservationLog.EntityTracker tracker, QaWorldSnapshot snap, int cap)
    {
        var groups = new Dictionary<int, (int Count, int Nearest, string Name)>();
        foreach (var (_, entity) in tracker.Entities)
        {
            if (!entity.Alive || !entity.Attackable || entity.TemplateId <= 0)
                continue;
            int dist = Dist(snap, entity.X, entity.Y);
            if (!groups.TryGetValue(entity.TemplateId, out var g))
                groups[entity.TemplateId] = (1, dist, entity.Name.Length > 0 ? entity.Name : $"npc_{entity.TemplateId}");
            else
                groups[entity.TemplateId] = (g.Count + 1, Math.Min(g.Nearest, dist), g.Name);
        }

        return groups
            .OrderBy(kv => kv.Value.Nearest)
            .Take(cap)
            .Select(kv => new PerceptionMobGroup(kv.Key, kv.Value.Name, 0, kv.Value.Count, kv.Value.Nearest))
            .ToList();
    }

    static PerceptionLoot ProjectLoot(FineageBotClient bot, QaWorldSnapshot snap)
    {
        int mine = bot.ObservationLog.ListGroundItemsInRange(900).Count;
        int? nearestId = bot.ObservationLog.TryPickNearestGroundItem(snap.SelfObjectId, 1200);
        int nearest = -1;
        if (nearestId is int id && bot.ObservationLog.TryGetGroundItemPosition(id, out int x, out int y, out _))
            nearest = Dist(snap, x, y);
        return new PerceptionLoot(mine, nearest);
    }

    static List<PerceptionQuest> ProjectQuests(QaWorldSnapshot snap) =>
        snap.ActiveQuests
            .Take(8)
            .Select(q => new PerceptionQuest(q.QuestId, q.Cond, $"{q.State}:{q.Cond}"))
            .ToList();

    static List<PerceptionGround> ProjectGrounds(QaWorldSnapshot snap, QaBehaviorContext ctx)
    {
        string region = ResolveGround(snap, ctx).StarterVillage;
        var list = new List<PerceptionGround>();
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (!string.Equals(ground.StarterVillage, region, StringComparison.OrdinalIgnoreCase))
                continue;
            if (snap.Level < ground.MinPlayerLevel - 2 || snap.Level > ground.MaxPlayerLevel + 4)
                continue;
            int dist = Dist(snap, ground.HuntAnchorX, ground.HuntAnchorY);
            int deaths = string.Equals(ground.Id, ctx.AutonomousState.CurrentGroundId, StringComparison.OrdinalIgnoreCase)
                ? ctx.AutonomousState.DeathsAtCurrentGround
                : 0;
            list.Add(new PerceptionGround(ground.Id, snap.Level, dist, deaths));
        }

        return list.OrderBy(g => g.Dist).Take(5).ToList();
    }

    static PerceptionLast10Min ProjectLast10(QaBehaviorContext ctx, QaWorldSnapshot snap)
    {
        var tracker = ctx.Bot.ObservationLog.Tracker;
        int xpPct = 0;
        if (ctx.ExpBeforeStep > 0 && snap.Exp > ctx.ExpBeforeStep)
            xpPct = (int)Math.Min(100, (snap.Exp - ctx.ExpBeforeStep) * 100 / Math.Max(1, ctx.ExpBeforeStep));
        return new PerceptionLast10Min(
            tracker.KillsBySelf,
            tracker.SelfDeaths,
            xpPct,
            snap.Inventory.Adena);
    }

    static List<PerceptionFailure> ProjectFailures(QaBehaviorContext ctx, int cap) =>
        ctx.HighSignal
            .Snapshot()
            .Where(e => e.Kind is "reject" or "death" or "behavior")
            .TakeLast(cap)
            .Select(e => new PerceptionFailure(
                Sanitize(e.Name),
                Sanitize(e.Detail),
                e.At.ToString("O")))
            .ToList();

    static int Pct(int cur, int max) => max <= 0 ? 100 : (int)Math.Clamp(cur * 100L / max, 0, 100);

    static int BagPct(QaWorldSnapshot snap)
    {
        const int cap = 80;
        return (int)Math.Clamp(snap.Inventory.Bag.Count * 100L / cap, 0, 100);
    }

    static string WeaponLabel(QaWorldSnapshot snap)
    {
        foreach (var item in snap.Inventory.Equipped)
        {
            if (item.EquippedSlot == 7 || item.BodySlot.Contains("rhand", StringComparison.OrdinalIgnoreCase))
                return $"item_{item.ItemId}";
        }

        return "none";
    }

    static int Dist(QaWorldSnapshot snap, int x, int y)
    {
        long dx = snap.X - x;
        long dy = snap.Y - y;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        string stripped = IpLike.Replace(text, "[addr]");
        if (stripped.Contains('@'))
            stripped = Regex.Replace(stripped, @"\S+@\S+", "[email]");
        return stripped;
    }
}