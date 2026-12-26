using System;
using System.IO;
using System.Linq;
using Godot;

internal static class BattleSaveFileTest
{
    public static void Run()
    {
        var sandbox = Directory.CreateTempSubdirectory("rule-evolution-save-");
        var path = Path.Combine(sandbox.FullName, "slot_1.json");
        try
        {
            Check(GameSaveManager.ReadSaveFile(path) == null, "空存档应返回空值");
            File.WriteAllText(path, "{\"Turn\":4,\"PlayerDeck\":{},\"EnemyDeck\":{}}");
            Check(GameSaveManager.ReadSaveFile(path) is { Turn: 4, CampaignSlot: 0, StageId: 0 }, "旧版存档应可作为训练场续战");

            File.WriteAllText(path, "{\"Turn\":");
            Check(GameSaveManager.ReadSaveFile(path) == null, "断裂的JSON应被识别为损坏存档");
            File.WriteAllText(path, "{}");
            Check(GameSaveManager.ReadSaveFile(path) == null, "缺少对局字段的JSON应被识别为损坏存档");
            File.WriteAllText(path, "{\"Turn\":4,\"PlayerDeck\":{\"Hand\":[null]},\"EnemyDeck\":{}}");
            Check(GameSaveManager.ReadSaveFile(path) == null, "损坏的手牌条目应被拒绝");

            var checkpoint = new BattleSave { Turn = 6, CampaignSlot = 2, StageId = 3, ActionPoints = 1 };
            Check(GameSaveManager.WriteSaveFile(path, checkpoint), "应能替换损坏的存档");
            Check(GameSaveManager.ReadSaveFile(path) is { Turn: 6, CampaignSlot: 2, StageId: 3, ActionPoints: 1 },
                "存档应还原关卡和战斗状态");

            if (OperatingSystem.IsWindows())
            {
                using (new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
                    Check(!GameSaveManager.WriteSaveFile(path, new BattleSave { Turn = 8 }), "锁定的Windows文件应返回写入失败");
                Check(GameSaveManager.ReadSaveFile(path)?.Turn == 6, "覆盖失败必须保留旧存档");
            }

            Check(GameSaveManager.WriteSaveFile(path, new BattleSave { Turn = 9 }), "应能原子替换有效存档");
            Check(GameSaveManager.ReadSaveFile(path)?.Turn == 9, "覆盖后应读取新存档");
            Check(sandbox.EnumerateFiles().Count() == 1, "写入结束后应清除临时文件");
        }
        finally
        {
            foreach (var file in sandbox.EnumerateFiles()) file.Delete();
            sandbox.Delete();
        }
        GD.Print("[PASS] BattleSaveFileTest：旧档、坏档、原子覆盖与失败保留");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
