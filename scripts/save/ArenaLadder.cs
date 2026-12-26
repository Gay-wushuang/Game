using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public sealed record ArenaOpponent(string Id, string Name, string Tactic, int UnlockAt, int WinPoints, int LossPoints,
    IReadOnlyList<string> Heroes, BattleRuleset Rules);

public sealed class ArenaProfile
{
    public int Rating { get; set; }
    public int PeakRating { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public int Streak { get; set; }
    public List<ArenaMatchRecord> Recent { get; set; } = [];
}

public sealed record ArenaMatchRecord(string Opponent, BattleOutcome Outcome, int RatingChange, int Rounds);

public static class ArenaLadder
{
    public const int TargetRating = 280;
    public static IReadOnlyList<ArenaOpponent> Opponents { get; } =
    [
        new("wind", "风刃小队", "斥候起手，刺客打低生命目标。优先压低斥候血量，减少对方增益回合。",
            0, 26, 8, ["hero_role_3", "hero_role_2"], new()
            {
                EnemyAttacks = 1, EnemyCardCodes = ["TA-005", "TA-010", "TA-009", "TP-001"],
                Description = "风刃小队擅长单体进攻，每回合最多主动攻击一次。",
            }),
        new("moon", "月环卫队", "先锋在前，祭司续航。准备额外伤害或真伤，防止战斗被护盾拖长。",
            50, 36, 14, ["hero_role_1", "hero_role_4"], new()
            {
                EnemyShield = 8, EnemyAttacks = 1, RoundLimit = 14, EnemyHeroHealthPercent = 85,
                EnemyCardCodes = ["TA-003", "TA-006", "TA-009", "TP-004", "TP-008"],
                Description = "月环卫队部署时获得 8 点护盾，擅长回复与复活。须在 14 回合内获胜。",
            }),
        new("veil", "断奏结社", "会削减行动点、打断攻击并攻击血量较低的英雄。主动锦囊与普攻轮换施压。",
            108, 46, 20, ["hero_role_2", "hero_role_3", "hero_role_4"], new()
            {
                EnemyAttacks = 2, EnemyCardsPerTurn = 2, EnemyDraw = 5, RoundLimit = 16, EnemyHeroHealthPercent = 80,
                EnemyCardCodes = ["TA-004", "TA-005", "TA-012", "TP-001", "TP-006", "TP-029", "TP-030"],
                Description = "断奏结社每回合抽 5 张牌，最多出 2 张，擅长消耗行动点与停止攻击。",
            }),
        new("crown", "星冠队", "四职业轮换，先锋进入半血时会临时获得护盾。考虑保留斩杀牌突破半血线。",
            190, 60, 28, ["hero_role_1", "hero_role_2", "hero_role_3", "hero_role_4"], new()
            {
                PlayerStartingAp = 6, EnemyAttacks = 2, EnemyCardsPerTurn = 1, EnemyDraw = 5, EnemyRallyShield = 24, RoundLimit = 18, EnemyHeroHealthPercent = 70,
                FatigueFromRound = 9,
                EnemyCardCodes = ["TA-005", "TA-009", "TA-010", "TA-012", "TP-001", "TP-004", "TP-030"],
                Description = "我方基础 6 AP。敌方先锋首次降至半血获 24 点盾。第 9 回合起，双方开始承受逐轮递增的疲劳伤害。",
            }),
    ];

    public static string Rank(int points) => points switch
    {
        >= TargetRating => "星冠",
        >= 190 => "金曜",
        >= 108 => "银羽",
        >= 50 => "青铜",
        _ => "见习",
    };

    public static bool IsUnlocked(ArenaProfile profile, ArenaOpponent opponent) => profile.PeakRating >= opponent.UnlockAt;

    public static ArenaProfile Read() => TryRead(out var profile) ? profile : new();

    public static BattleScenario Queue(ArenaOpponent opponent, ArenaProfile profile) => new(opponent.Name, SceneRouter.Scenes.Arena)
    {
        Rules = opponent.Rules,
        EnemyHeroIds = opponent.Heroes,
        RewardSource = "arena",
        RewardKey = opponent.Id,
        Seed = 77100 + Opponents.ToList().IndexOf(opponent) * 359 + (profile.Wins + profile.Losses + profile.Draws) % 991,
        Report = report => Record(opponent, report),
    };

    public static string Record(ArenaOpponent opponent, ScenarioReport report)
    {
        if (report.Outcome == BattleOutcome.Playing) return "";
        if (!TryRead(out var profile)) return "竞技记录读取失败。";
        var previous = profile.Rating;
        var priorPeak = profile.PeakRating;
        switch (report.Outcome)
        {
            case BattleOutcome.PlayerVictory:
                profile.Wins++;
                profile.Streak++;
                var canGain = opponent.UnlockAt >= Opponents.Last(candidate => IsUnlocked(profile, candidate)).UnlockAt;
                var gain = canGain ? opponent.WinPoints + Math.Min(3, profile.Streak - 1) * 2 : Math.Min(7, opponent.WinPoints);
                var retiredLimit = Opponents.FirstOrDefault(candidate => candidate.UnlockAt > opponent.UnlockAt)?.UnlockAt ?? int.MaxValue;
                if (!canGain) gain = Math.Min(gain, Math.Max(0, retiredLimit - profile.Rating));
                profile.Rating += gain;
                break;
            case BattleOutcome.EnemyVictory:
                profile.Losses++;
                profile.Streak = 0;
                profile.Rating = Math.Max(0, profile.Rating - opponent.LossPoints);
                break;
            case BattleOutcome.Draw:
                profile.Draws++;
                profile.Streak = 0;
                break;
        }
        profile.PeakRating = Math.Max(profile.Rating, profile.PeakRating);
        var change = profile.Rating - previous;
        profile.Recent.Insert(0, new(opponent.Name, report.Outcome, change, report.Rounds));
        if (profile.Recent.Count > 8) profile.Recent.RemoveRange(8, profile.Recent.Count - 8);
        if (!PlayerDataFile.Write(SavePath, profile)) return "竞技记录保存失败。";
        var promoted = Rank(profile.PeakRating) != Rank(priorPeak) ? $"，首次达到「{Rank(profile.PeakRating)}」" : "";
        return $"竞技积分 {change:+0;-0;0}，现为 {profile.Rating} · {Rank(profile.Rating)}{promoted}";
    }

    private static string SavePath => Path.Combine(PlayerDataFile.Folder, "arena.json");

    private static bool TryRead(out ArenaProfile profile)
    {
        profile = new();
        if (!File.Exists(SavePath)) return true;
        if (PlayerDataFile.Read<ArenaProfile>(SavePath) is not { Recent: not null } loaded
            || loaded.Rating < 0 || loaded.PeakRating < loaded.Rating) return false;
        profile = loaded;
        return true;
    }
}
