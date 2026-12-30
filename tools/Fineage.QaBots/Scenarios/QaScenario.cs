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
    public int ProgressStallSeconds { get; set; } = 30;
    public int CommandTimeoutSeconds { get; set; } = 12;
    public bool ForbidLoadtestCombat { get; set; } = true;
    public List<QaWaypoint> Waypoints { get; set; } = [];
    public List<QaScenarioStep> Steps { get; set; } = [];
    /// <summary>TI gremlin template (Cedric hall / village road, npc 20001).</summary>
    public int? FightNpcTemplateId { get; set; } = 20001;
    public string Password { get; set; } = "";
}

public sealed class QaWaypoint
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
}

public sealed class QaScenarioStep
{
    public string Id { get; set; } = "";
    public string Behavior { get; set; } = "";
}