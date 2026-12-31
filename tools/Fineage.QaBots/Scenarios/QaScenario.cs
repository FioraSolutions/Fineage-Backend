using Fineage.Accounts;

namespace Fineage.QaBots.Scenarios;

public sealed class QaScenario
{
    public string Name { get; set; } = "unnamed";
    public int Seed { get; set; } = 1565;
    public int BotCount { get; set; } = 1;
    public int DurationSeconds { get; set; } = 180;
    public int RampUpSeconds { get; set; } = 5;
    public int ClassId { get; set; } = 0;
    public int Race { get; set; } = Fineage.Accounts.HumanClasses.RaceHuman;
    public int SpawnX { get; set; } = -71338;
    public int SpawnY { get; set; } = 258271;
    public int SpawnZ { get; set; } = -3104;
    public string AccountPrefix { get; set; } = "qabot";
    public bool AppendRunIdToAccountPrefix { get; set; } = true;
    public string LoginHost { get; set; } = "127.0.0.1";
    public int LoginPort { get; set; } = 9106;
    public int ZonePort { get; set; } = 9777;
    public int ExpectedStartingLevel { get; set; } = 1;
    public int HuntingLaneSpacingX { get; set; } = 520;
    public int HuntingLaneSpacingY { get; set; } = 380;
    public List<QaBotProfile> Bots { get; set; } = [];
    public int ProgressStallSeconds { get; set; } = 30;
    public int CommandTimeoutSeconds { get; set; } = 12;
    public bool ForbidLoadtestCombat { get; set; } = true;

    /// <summary>
    /// Town/hub scenarios list spawn coordinates that differ from the class creation template. The harness relocates
    /// with the load-test <c>TeleportToLocation</c> path (requires <c>FINEAGE_ZONE_LOADTEST_TELEPORT=1</c> in CI).
    /// </summary>
    public bool PlaceBotsAtScenarioSpawn { get; set; } = true;

    /// <summary>
    /// Bots send load-test <c>TeleportToLocation</c> on enter (zone needs <c>FINEAGE_ZONE_LOADTEST_TELEPORT=1</c>).
    /// Used for party/clan co-spawn (clan invite AOI) and smoke-2c grocer start (one walk leg to gremlins).
    /// </summary>
    public bool RequireLoadtestSpawnRelocate { get; set; }
    public List<QaWaypoint> Waypoints { get; set; } = [];
    public List<QaScenarioStep> Steps { get; set; } = [];
    /// <summary>TI gremlin template (Cedric hall / village road, npc 20001).</summary>
    public int? FightNpcTemplateId { get; set; } = 20001;
    /// <summary>Used by <c>grind_level</c> (level 1→N before quests).</summary>
    public int? TargetLevel { get; set; }
    /// <summary>Optional override for <c>grind_hunting_ground</c> (defaults to level band).</summary>
    public string? HuntingGroundId { get; set; }
    public string Password { get; set; } = "";
    /// <summary>Wall-clock soak: repeat <see cref="Steps"/> until duration elapses.</summary>
    public bool Soak { get; set; }
    /// <summary>Nightly default (60m); override with <c>FINEAGE_QA_SOAK_SECONDS</c>.</summary>
    public int SoakDurationSeconds { get; set; } = 3600;
    public int MetricsSampleIntervalSeconds { get; set; } = 15;
    public string PerfGateScenarioName { get; set; } = "bots-50-town";
    public int BaselineSettleSeconds { get; set; } = 45;
    public int RunnerOverloadLagMs { get; set; } = 500;

    public int EffectiveSoakDurationSeconds()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("FINEAGE_QA_SOAK_SECONDS"), out int env) && env > 0)
            return env;
        return SoakDurationSeconds > 0 ? SoakDurationSeconds : 3600;
    }
}

public sealed class QaWaypoint
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
}

public sealed class QaBotProfile
{
    public int BotId { get; set; }
    public int ClassId { get; set; }
    public int Race { get; set; } = HumanClasses.RaceHuman;
    public int? ExpectedStartingLevel { get; set; }
    public int? SpawnX { get; set; }
    public int? SpawnY { get; set; }
    public int? SpawnZ { get; set; }
    public int? FightNpcTemplateId { get; set; }
}

public sealed class QaScenarioStep
{
    public string Id { get; set; } = "";
    public string Behavior { get; set; } = "";
    public int? NpcTemplateId { get; set; }
    public int? QuestId { get; set; }
    /// <summary>When null, <c>quest_dialog</c> stops after a terminal page or a matched <see cref="LinkLabelContains"/> click.</summary>
    public int? ExpectCond { get; set; }
    public int? ExpectItemId { get; set; }
    public int? FightNpcTemplateId { get; set; }
    public int? SkillId { get; set; }
    public int? TargetLevel { get; set; }
    /// <summary>Pick the first link whose label contains this text (case-insensitive).</summary>
    public string? LinkLabelContains { get; set; }
    public bool ExpectCompleted { get; set; }
    public List<QaWaypoint>? Waypoints { get; set; }
    public string? HuntingGroundId { get; set; }
    public int? GatekeeperNpcTemplateId { get; set; }
    public string? TeleportList { get; set; }
    public int? TeleportDestinationId { get; set; }
    public int? MerchantNpcTemplateId { get; set; }
    public int? BuyListId { get; set; }
    public int? BuyItemId { get; set; }
    public int? BuyCount { get; set; }
    public int? ShotItemId { get; set; }
    /// <summary>When set, only this bot runs the step.</summary>
    public int? BotId { get; set; }
    public int? TargetBotId { get; set; }
    public int? InviterBotId { get; set; }
    /// <summary>party_answer: accept | decline | expire</summary>
    public string? PartyResponse { get; set; }
    public string? ClanName { get; set; }
    /// <summary>clan_create_expect: level | member | ok</summary>
    public string? ClanExpect { get; set; }
    public int? MoveAwayUnits { get; set; }
}