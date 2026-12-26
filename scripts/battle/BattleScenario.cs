using System;
using System.Collections.Generic;

public sealed record BattleRuleset
{
    public int PlayerStartingAp { get; init; } = BattleState.DefaultActionPoints;
    public int EnemyStartingAp { get; init; } = BattleState.DefaultActionPoints;
    public int PlayerDraw { get; init; } = 4;
    public int EnemyDraw { get; init; } = 4;
    public int EnemyShield { get; init; }
    public int EnemyHeroHealthPercent { get; init; } = 100;
    public int EnemyRallyShield { get; init; }
    public int FatigueFromRound { get; init; }
    public int RoundLimit { get; init; }
    public int EnemyAttacks { get; init; }
    public int EnemyCardsPerTurn { get; init; } = 1;
    public string[] EnemyCardCodes { get; init; } = [];
    public string Description { get; init; } = "";
}

public sealed record ScenarioReport(BattleOutcome Outcome, int Rounds, long Seconds, int PlayerSurvivors);

public sealed record BattleScenario(string Name, string ReturnScene)
{
    public IReadOnlyList<string> EnemyMonsterPaths { get; init; } = [];
    public IReadOnlyList<string> EnemyHeroIds { get; init; } = [];
    public BattleRuleset Rules { get; init; } = new();
    public Func<ScenarioReport, string>? Report { get; init; }
    public string RewardSource { get; init; } = "";
    public string RewardKey { get; init; } = "";
    public int Seed { get; init; } = 77111;
}

public static class BattleScenarioSession
{
    public static BattleScenario? Current { get; private set; }

    public static void Start(BattleScenario scenario)
    {
        StoryRun.StartTraining();
        Current = scenario;
    }

    public static void Clear() => Current = null;
}
