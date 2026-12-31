using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>第一章按档案记录已到达的结局。回溯、重玩均不会撤销已经开放的入口。</summary>
public static class ReliefProgress
{
    private static string SavePath => Path.Combine(PlayerDataFile.Folder, "relief.json");

    public static IReadOnlyList<string> Endings => Read() ?? [];
    public static string FirstEnding => Endings.FirstOrDefault() ?? "";
    public static bool Unlocked => Endings.Count > 0 || HasEarlierProgress();

    private static List<string>? Read()
    {
        if (!File.Exists(SavePath)) return [];
        var list = PlayerDataFile.Read<List<string>>(SavePath);
        return list == null || list.Any(string.IsNullOrWhiteSpace) ? null : list;
    }

    // 仅在抵达终局时写入。损坏的记录保持原样，避免重玩把旧结局覆盖掉。
    public static bool Complete(string ending)
    {
        if (string.IsNullOrWhiteSpace(ending) || Read() is not { } list) return false;
        ending = ending.Trim();
        if (list.Contains(ending, StringComparer.Ordinal)) return true;
        list.Add(ending);
        return PlayerDataFile.Write(SavePath, list);
    }

    private static bool HasEarlierProgress()
    {
        // 兼容旧版存档。只访问菜单、修改设置、生成空学院档案都不算玩过。
        if (LegacyCampaign.HasProgress() || DeckPresetStore.LegacyCardIds().Any()) return true;
        var academy = PlayerProgress.Read();
        if (academy.RecruitedCards.Count > 0 || academy.Claims.Count > 0 ||
            academy.Heroes.Values.Any(h => h.Ranks.Count > 0)) return true;
        var arena = ArenaLadder.Read();
        if (arena.Recent.Count > 0 || arena.Wins + arena.Losses + arena.Draws > 0 ||
            ChallengeRun.Definitions.Any(c => ChallengeRun.RecordFor(c.Id)?.Attempts > 0)) return true;
        // 旧版战斗槽位固定放在 user://saves，隔离档案不能从本机其他玩家继承它们。
        return Environment.GetEnvironmentVariable("RULE_EVOLUTION_PROFILE_PATH") == null &&
            GameSaveManager.Instance is { } manager &&
            Enumerable.Range(1, GameSaveManager.SlotCount).Any(manager.HasReadableSave);
    }
}
