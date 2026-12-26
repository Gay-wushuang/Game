using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed record StoryStage(int Id, string Name, string Description, string Recommendation,
    int FirstClearPoints, IReadOnlyList<string> Enemies)
{
    public int ChapterId { get; init; } = 1;
    public BattleRuleset? Rules { get; init; }
}

public sealed record StoryChapter(int Id, string Name, string Synopsis, int FirstStageId, int LastStageId);

public sealed record StoryResult(bool FirstClear, int PointsAwarded, int NextStageId, bool Saved);

public sealed class CampaignSave
{
    public int LastStage { get; set; }
    public HashSet<int> ClearedStages { get; set; } = [];
    public Dictionary<int, int> BestRounds { get; set; } = [];
    public int Merit { get; set; }
    public long PlayedSeconds { get; set; }
    public DateTimeOffset SavedAt { get; set; }
}

public static class StoryRun
{
    public const int SlotCount = 4;
    public const string ChapterName = "迷雾森林的试炼";
    private const string MonsterPath = "res://data/monsters/";
    private static readonly string[] ArchiveDefense = ["TA-003", "TA-006", "TA-009", "TP-001", "TP-009"];
    private static readonly string[] ObservatoryControl = ["TA-005", "TA-006", "TA-012", "TA-014", "TP-001", "TP-009"];
    public static IReadOnlyList<StoryChapter> Chapters { get; } =
    [
        new(1, ChapterName, "完成学院的第一次实战考核，找出后山雾气的来处。", 1, 3),
        new(2, "回响档案馆", "雾源留下的星轨符文打开了地下档案馆。唤醒封印前，先击败仍在执行旧命令的守卫。", 4, 6),
        new(3, "天穹观测塔", "失控的信标正在重写星轨。穿过接驳桥，登上塔顶，让星图恢复运转。", 7, 9),
    ];
    public static IReadOnlyList<StoryStage> Stages { get; } =
    [
        new(1, "森林入口", "学院后山的树魔挡住了巡逻路线。带领小队清理入口，重新打开通往森林深处的道路。",
            "先部署英雄，再用职业克制或伤害锦囊击倒树魔。", 10,
            [MonsterPath + "forest_scout.tres", MonsterPath + "forest_scout.tres"]),
        new(2, "枯木迷宫", "枯木交错，树魔躲在结实的荆棘守卫背后。穿过迷宫，找出雾气的来处。",
            "优先集中攻击一个目标，布置被动锦囊防御敌方回合。", 20,
            [MonsterPath + "forest_guard.tres", MonsterPath + "forest_scout.tres", MonsterPath + "forest_scout.tres"]),
        new(3, "迷雾主宰", "森林深处的迷雾主宰与荆棘守卫守着雾源。击败两者，完成学院的实战考核。",
            "留意反伤，用治疗、护盾和控制维持能持续攻击的英雄。", 35,
            [MonsterPath + "forest_lord.tres", MonsterPath + "forest_guard.tres"]),
        new(4, "回响门岗", "雾中拾回的符文激活了档案馆入口。两具门卫重现了昔日的防御阵形。",
            "先削掉一具门卫的护盾，再集中攻击，避免同时承受两名守卫反伤。", 25,
            [MonsterPath + "archive_warder.tres", MonsterPath + "archive_warder.tres"])
        {
            ChapterId = 2,
            Rules = new() { EnemyShield = 9, EnemyCardCodes = ArchiveDefense,
                Description = "两名敌人各带 9 点开局护盾。敌方使用治疗、护盾及反击锦囊。" },
        },
        new(5, "无灯书库", "自行巡游的书库守卫熄灭了照明。小星只能间歇打开应急供能。",
            "行动点紧张，保留零费牌和资源牌。高攻击英雄可以尽快切断敌方的连续进攻。", 30,
            [MonsterPath + "archive_scribe.tres", MonsterPath + "archive_warder.tres", MonsterPath + "archive_scribe.tres"])
        {
            ChapterId = 2,
            Rules = new() { PlayerStartingAp = 4, EnemyStartingAp = 4, EnemyAttacks = 2,
                EnemyCardCodes = ["TA-005", "TA-014", "TP-001", "TP-008"],
                Description = "双方基础行动点降为 4。敌方每回合最多执行两次普通攻击。" },
        },
        new(6, "封存圣像", "档案馆核心仍守着一段被删去的星图。守护圣像会在裂纹扩散时启动最后的封存程序。",
            "先处理护卫，用护盾或治疗维持队伍。圣像启动强化护盾后再投入高伤害锦囊。", 45,
            [MonsterPath + "archive_regent.tres", MonsterPath + "archive_warder.tres"])
        {
            ChapterId = 2,
            Rules = new() { EnemyRallyShield = 24, EnemyAttacks = 2, EnemyCardCodes = ArchiveDefense,
                Description = "封存圣像首次降至半血时获得 24 点护盾。一次将它击倒可以绕过强化。" },
        },
        new(7, "限时接驳", "星轨信标让接驳桥开始折叠。必须在桥闭合前清理所有拦截者。",
            "多出的行动点可用于同时出牌和攻击。优先清掉脆弱的巡星机，再处理护卫。", 30,
            [MonsterPath + "orbit_wing.tres", MonsterPath + "orbit_warden.tres", MonsterPath + "orbit_wing.tres"])
        {
            ChapterId = 3,
            Rules = new() { PlayerStartingAp = 6, RoundLimit = 8, EnemyAttacks = 2,
                EnemyCardCodes = ["TA-005", "TA-006", "TP-001", "TP-009"],
                Description = "我方每回合基础 6 AP。必须在第 8 回合结束前击倒全部敌人。" },
        },
        new(8, "镜轨走廊", "走廊深处的控制台同时驱动两支守卫。反射出来的每个指令都会消耗额外的卡牌。",
            "用多出的手牌布置伏牌，或留出行动点清掉敌人。优先压制会连续打出锦囊的敌方战线。", 35,
            [MonsterPath + "orbit_warden.tres", MonsterPath + "orbit_wing.tres", MonsterPath + "orbit_warden.tres"])
        {
            ChapterId = 3,
            Rules = new() { PlayerDraw = 5, EnemyDraw = 5, EnemyAttacks = 2, EnemyCardsPerTurn = 2,
                EnemyCardCodes = ObservatoryControl,
                Description = "双方每回合抽 5 张。敌方有足够行动点时可打出两张锦囊。" },
        },
        new(9, "停转的星盘", "塔顶星盘反复重写同一段错误的星轨。击倒司仪与巡星机，赶在最后一次校准前关闭信标。",
            "在时限内保住高攻击英雄。提前考虑首领的强化护盾，关键回合集中打出进攻牌。", 60,
            [MonsterPath + "orbit_arbiter.tres", MonsterPath + "orbit_warden.tres", MonsterPath + "orbit_wing.tres"])
        {
            ChapterId = 3,
            Rules = new() { PlayerDraw = 5, PlayerStartingAp = 6, EnemyShield = 6, EnemyRallyShield = 30,
                RoundLimit = 12, EnemyAttacks = 2, EnemyCardsPerTurn = 2, EnemyCardCodes = ObservatoryControl,
                Description = "敌方各有 6 点开局护盾。司仪首次降至半血获得 30 点护盾。我方基础 6 AP，每回合抽 5 张。第 12 回合结束前需击倒全部敌人。" },
        },
    ];

    public static int ActiveSlot { get; private set; }
    public static StoryStage? CurrentStage { get; private set; }
    public static StoryStage? PreviewStage { get; private set; }
    public static bool IsTraining => CurrentStage == null;

    public static StoryStage? FindStage(int stageId) => Stages.FirstOrDefault(stage => stage.Id == stageId);

    public static StoryChapter ChapterFor(StoryStage stage) => Chapters.First(chapter => chapter.Id == stage.ChapterId);

    public static bool IsUnlocked(CampaignSave? save, int stageId) =>
        FindStage(stageId) != null && (stageId == 1 || save?.ClearedStages.Contains(stageId - 1) == true);

    public static bool OpenSlot(int slot)
    {
        if (slot < 1 || slot > SlotCount) return false;
        var save = ReadSlot(slot);
        if (save == null)
        {
            if (HasSlotFile(slot) || !WriteSlot(slot, new CampaignSave())) return false;
        }
        BattleScenarioSession.Clear();
        ActiveSlot = slot;
        CurrentStage = null;
        PreviewStage = FindStage(save?.LastStage ?? 0) ?? Stages[0];
        return true;
    }

    public static bool SelectStage(int stageId)
    {
        if (ActiveSlot == 0 || !IsUnlocked(ReadSlot(ActiveSlot), stageId)) return false;
        BattleScenarioSession.Clear();
        CurrentStage = PreviewStage = FindStage(stageId);
        return CurrentStage != null;
    }

    public static void SetPreview(int stageId) => PreviewStage = FindStage(stageId);

    public static void StartTraining()
    {
        ActiveSlot = 0;
        CurrentStage = null;
        PreviewStage = null;
    }

    public static void RestoreBattle(int slot, int stageId)
    {
        StartTraining();
        if (slot < 1 || slot > SlotCount || FindStage(stageId) is not { } stage) return;
        ActiveSlot = slot;
        CurrentStage = PreviewStage = stage;
    }

    public static StoryResult RecordOutcome(BattleOutcome outcome, int rounds, long seconds)
    {
        if (ActiveSlot == 0 || CurrentStage is not { } stage || outcome == BattleOutcome.Playing)
            return new(false, 0, 0, true);

        var save = ReadSlot(ActiveSlot);
        if (save == null) return new(false, 0, 0, false);
        var firstClear = outcome == BattleOutcome.PlayerVictory && save.ClearedStages.Add(stage.Id);
        var points = firstClear ? stage.FirstClearPoints : 0;
        save.Merit += points;
        save.LastStage = stage.Id;
        save.PlayedSeconds += Math.Max(0, seconds);
        if (outcome == BattleOutcome.PlayerVictory && rounds > 0 &&
            (!save.BestRounds.TryGetValue(stage.Id, out var best) || best > rounds))
            save.BestRounds[stage.Id] = rounds;
        if (!WriteSlot(ActiveSlot, save)) return new(false, 0, 0, false);
        var next = outcome == BattleOutcome.PlayerVictory && IsUnlocked(save, stage.Id + 1) ? stage.Id + 1 : 0;
        return new(firstClear, points, next, true);
    }

    public static bool HasSlotFile(int slot) => File.Exists(SlotPath(slot));

    public static CampaignSave? ReadSlot(int slot)
    {
        var save = PlayerDataFile.Read<CampaignSave>(SlotPath(slot));
        return save?.ClearedStages == null || save.BestRounds == null ? null : save;
    }

    public static bool CopySlot(int source, int target) =>
        !HasSlotFile(target) && ReadSlot(source) is { } save && WriteSlot(target, save);

    public static bool DeleteSlot(int slot)
    {
        try
        {
            File.Delete(SlotPath(slot));
            if (slot == ActiveSlot) StartTraining();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"故事存档删除失败：{error.Message}");
            return false;
        }
    }

    public static CampaignSave? Latest() => Enumerable.Range(1, SlotCount).Select(ReadSlot)
        .Where(save => save != null).OrderByDescending(save => save!.SavedAt).FirstOrDefault();

    private static bool WriteSlot(int slot, CampaignSave save)
    {
        save.SavedAt = DateTimeOffset.Now;
        return PlayerDataFile.Write(SlotPath(slot), save);
    }

    private static string SlotPath(int slot) => Path.Combine(PlayerDataFile.Folder, $"campaign_{slot}.json");
}

internal static class PlayerDataFile
{
    internal static string Folder => System.Environment.GetEnvironmentVariable("RULE_EVOLUTION_PROFILE_PATH") ??
        ProjectSettings.GlobalizePath("user://profile");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    internal static T? Read<T>(string path, bool warnOnFailure = true) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream, Options);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (warnOnFailure) GD.PushWarning($"无法读取玩家存档：{error.Message}");
            return null;
        }
    }

    internal static bool Write<T>(string path, T data, bool warnOnFailure = true)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, Options);
                stream.Flush(flushToDisk: true);
            }
            // 同目录临时文件确保完整写入后才替换已有存档。
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (warnOnFailure) GD.PushWarning($"无法保存玩家进度：{error.Message}");
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
