using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed class CampaignSave
{
    public int LastStage { get; set; }
    public HashSet<int> ClearedStages { get; set; } = [];
    public Dictionary<int, int> BestRounds { get; set; } = [];
    public int Merit { get; set; }
    public long PlayedSeconds { get; set; }
    public DateTimeOffset SavedAt { get; set; }
}

// 旧战役通关记录只读，用于保留解锁和补给迁移。
internal static class LegacyCampaign
{
    internal const int SlotCount = 4;
    internal const int StageCount = 9;

    internal static CampaignSave? ReadSlot(int slot)
    {
        var path = Path.Combine(PlayerDataFile.Folder, $"campaign_{slot}.json");
        var save = PlayerDataFile.Read<CampaignSave>(path);
        return save?.ClearedStages == null || save.BestRounds == null ? null : save;
    }

    internal static bool HasProgress() => Enumerable.Range(1, SlotCount).Any(slot => ReadSlot(slot) != null);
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
