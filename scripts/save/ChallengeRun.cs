using System;
using System.Collections.Generic;
using System.IO;

public sealed record ChallengeDefinition(
    string Id, string Name, string Description, string Tactic,
    int SilverRounds, int GoldRounds, int GoldSurvivors,
    IReadOnlyList<string> Opponents, BattleRuleset Rules, int Seed)
{
    public string MedalGoal => $"铜牌 · 获胜\n银牌 · {SilverRounds} 回合内获胜\n金牌 · {GoldRounds} 回合内获胜且至少 {GoldSurvivors} 名英雄存活";
}

public sealed class ChallengeRecord
{
    public int Medal { get; set; }
    public int Wins { get; set; }
    public int Attempts { get; set; }
    public int BestRounds { get; set; }
    public int BestSurvivors { get; set; }
    public long BestSeconds { get; set; }
}

public static class ChallengeRun
{
    public const string Scene = "res://scenes/challenge_ui.tscn";
    private const string Monsters = "res://data/monsters/";
    private static readonly int[] MedalSupplies = [8, 12, 18];
    private static readonly string[] Medals = ["未获奖牌", "铜牌", "银牌", "金牌"];

    public static IReadOnlyList<ChallengeDefinition> Definitions { get; } =
    [
        new("sprint", "疾行考核", "六个回合内击破拦截小队。行动点宽裕，耐心等牌的代价是丢掉回合。",
            "用伤害锦囊配合英雄攻击，快速打开缺口。", 5, 3, 3,
            [Monsters + "orbit_wing.tres", Monsters + "archive_scribe.tres", Monsters + "forest_scout.tres"],
            new()
            {
                PlayerStartingAp = 7, PlayerDraw = 5, RoundLimit = 6, EnemyAttacks = 2,
                EnemyCardCodes = ["TA-005", "TP-001"],
                Description = "我方基础 7 AP，每回合抽 5 张。第 6 回合结束前消灭全部敌人。",
            }, 77125),
        new("ration", "补给封锁", "学院拨给小队的行动点和手牌都很少。靠部署、低费牌和持续压力破解防线。",
            "零费升星、抽牌类锦囊和低费伏牌能省下出击的行动点。", 6, 4, 4,
            [Monsters + "archive_warder.tres", Monsters + "forest_scout.tres", Monsters + "forest_scout.tres"],
            new()
            {
                PlayerStartingAp = 3, PlayerDraw = 2, EnemyAttacks = 1,
                EnemyCardCodes = ["TA-003", "TP-009"],
                Description = "我方基础 3 AP，每回合抽 2 张。回合不限。",
            }, 77204),
        new("citadel", "坚壁破阵", "先击破两道防御层，再解决高反伤的圣像。反击会淘汰缺乏保护的进攻手。",
            "真伤可绕过护盾。根据首领血量决定是抢在强化前终结，还是先稳住我方阵线。", 7, 5, 4,
            [Monsters + "archive_regent.tres", Monsters + "archive_warder.tres"],
            new()
            {
                PlayerStartingAp = 6, EnemyShield = 16, EnemyRallyShield = 25, EnemyAttacks = 2,
                EnemyCardCodes = ["TA-003", "TA-006", "TA-009", "TP-001", "TP-009"],
                Description = "我方基础 6 AP。敌方各有 16 点开局护盾，圣像首次降至半血再获得 25 点护盾。",
            }, 77313),
    ];

    public static string MedalName(int medal) => Medals[Math.Clamp(medal, 0, Medals.Length - 1)];

    public static ChallengeRecord? RecordFor(string id) => Read()?.GetValueOrDefault(id);

    public static BattleScenario ScenarioFor(ChallengeDefinition challenge) => new(challenge.Name, Scene)
    {
        EnemyMonsterPaths = challenge.Opponents,
        Rules = challenge.Rules,
        Seed = challenge.Seed,
        Report = report => RecordResult(challenge, report),
    };

    internal static string RecordResult(ChallengeDefinition challenge, ScenarioReport report)
    {
        var all = Read();
        if (all == null) return "挑战记录无法读取。";
        if (!all.TryGetValue(challenge.Id, out var record)) all[challenge.Id] = record = new();
        record.Attempts++;
        if (report.Outcome != BattleOutcome.PlayerVictory)
            return Write(all) ? $"挑战未完成 · 已尝试 {record.Attempts} 次" : "挑战记录保存失败。";

        var medal = report.Rounds <= challenge.GoldRounds && report.PlayerSurvivors >= challenge.GoldSurvivors ? 3
            : report.Rounds <= challenge.SilverRounds ? 2 : 1;
        var previousMedal = record.Medal;
        record.Medal = Math.Max(previousMedal, medal);
        record.Wins++;
        var best = record.BestRounds == 0 || report.Rounds < record.BestRounds ||
            report.Rounds == record.BestRounds && (report.PlayerSurvivors > record.BestSurvivors ||
                report.PlayerSurvivors == record.BestSurvivors && report.Seconds < record.BestSeconds);
        if (best)
        {
            record.BestRounds = report.Rounds;
            record.BestSurvivors = report.PlayerSurvivors;
            record.BestSeconds = report.Seconds;
        }

        var rewards = 0;
        for (var rank = 1; rank <= record.Medal; rank++)
        {
            var amount = MedalSupplies[rank - 1];
            if (!PlayerProgress.TryAward($"challenge:{challenge.Id}:medal:{rank}", amount))
                return "奖牌补给保存失败。下次获胜后可再次领取。";
            if (rank > previousMedal) rewards += amount;
        }
        if (!Write(all)) return "挑战记录保存失败，已发放的奖牌补给会保留。";

        var rewardText = rewards > 0 ? $"\n新奖牌奖励 · {rewards} 学院补给" : "";
        var bestText = best ? "\n刷新个人最佳" : "";
        return $"{MedalName(medal)} · 历史最高为{MedalName(record.Medal)}{rewardText}{bestText}";
    }

    private static string SavePath => Path.Combine(PlayerDataFile.Folder, "challenges.json");
    private static Dictionary<string, ChallengeRecord>? Read()
    {
        if (!File.Exists(SavePath)) return new();
        var records = PlayerDataFile.Read<Dictionary<string, ChallengeRecord>>(SavePath);
        if (records == null) return null;
        foreach (var record in records.Values)
            if (record == null || record.Medal is < 0 or > 3 || record.Wins < 0 || record.Attempts < record.Wins ||
                record.BestRounds < 0 || record.BestSurvivors < 0 || record.BestSeconds < 0) return null;
        return records;
    }
    private static bool Write(Dictionary<string, ChallengeRecord> records) => PlayerDataFile.Write(SavePath, records);
}
