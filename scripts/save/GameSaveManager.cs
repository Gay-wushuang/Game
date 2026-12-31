using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

public partial class GameSaveManager : Node
{
    public const int SlotCount = 4;
    private const string SaveDirectory = "user://saves";
    public static GameSaveManager Instance { get; private set; } = null!;
    public static List<string> SelectedDeckIds { get; } = [];
    public static List<string> SelectedHeroIds { get; } = [];
    public BattleSave? PendingSave { get; set; }
    public int PendingLoadSlot { get; set; }
    public bool SavingBecauseFull { get; set; }
    public int PendingLoadAfterSave { get; set; }
    public bool ResumePendingSave { get; set; }

    public override void _Ready()
    {
        Instance = this;
    }

    public bool HasSave(int slot) => File.Exists(SlotPath(slot));
    public bool HasReadableSave(int slot) => Read(slot) != null;
    public bool CanResume(int slot) => Read(slot) is { IsRetiredCampaign: false };
    public int FirstEmptySlot() => Enumerable.Range(1, SlotCount).FirstOrDefault(slot => !HasSave(slot));

    public bool Write(int slot, BattleSave save) => WriteSaveFile(SlotPath(slot), save);
    public BattleSave? Read(int slot) => ReadSaveFile(SlotPath(slot));

    public bool Delete(int slot)
    {
        var path = SlotPath(slot);
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"无法删除存档槽 {slot}。{error.Message}");
            return false;
        }
    }

    public string Describe(int slot)
    {
        var save = Read(slot);
        if (save is { IsRetiredCampaign: true }) return $"旧战役 · 已下线\n{save.SavedAt}";
        if (save != null) return $"第 {save.Turn} 回合 · AP {save.ActionPoints}\n{save.SavedAt}";
        return HasSave(slot) ? "存档损坏，无法读取" : "空存档";
    }

    public BattleSave? ConsumePendingLoad()
    {
        if (ResumePendingSave && PendingSave is { } pending)
        {
            ResumePendingSave = false;
            PendingSave = null;
            return pending.IsRetiredCampaign ? null : pending;
        }
        if (PendingLoadSlot <= 0) return null;
        var slot = PendingLoadSlot;
        PendingLoadSlot = 0;
        return Read(slot) is { IsRetiredCampaign: false } saved ? saved : null;
    }

    private static string SlotPath(int slot)
    {
        if (slot < 1 || slot > SlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
        return ProjectSettings.GlobalizePath($"{SaveDirectory}/slot_{slot}.json");
    }

    internal static bool WriteSaveFile(string path, BattleSave save)
    {
        if (!IsValid(save)) return false;

        var previousTimestamp = save.SavedAt;
        save.SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        if (PlayerDataFile.Write(path, save, warnOnFailure: false)) return true;
        save.SavedAt = previousTimestamp;
        return false;
    }

    internal static BattleSave? ReadSaveFile(string path)
    {
        var save = PlayerDataFile.Read<BattleSave>(path, warnOnFailure: false);
        return IsValid(save) ? save : null;
    }

    private static bool IsValid(BattleSave? save)
    {
        if (save is not { Turn: >= 1, ActionPoints: >= 0, EnemyActionPoints: >= 0 }) return false;
        if (save.SelectedDeckIds == null || save.PlayerHeroBagIds == null || save.EnemyHeroBagIds == null || save.Passives == null ||
            save.RuntimeInts == null || save.RuntimeStrings == null || save.RuntimeFlags == null) return false;
        if (!IsValid(save.PlayerDeck) || !IsValid(save.EnemyDeck) || !IsValid(save.PlayerSlots) || !IsValid(save.EnemySlots)) return false;
        return save.Passives.All(passive => passive != null && (passive.OwnerId is "player" or "ai") &&
            passive.SlotIndex >= 0 && passive.SlotIndex < BattleState.PassiveGateCapacity && IsValid(passive.Card));
    }

    private static bool IsValid(DeckSave? deck) => deck != null &&
        IsValid(deck.Draw) && IsValid(deck.Hand) && IsValid(deck.Discard) && IsValid(deck.Exile);

    private static bool IsValid(List<CardSave>? cards) => cards != null && cards.All(IsValid);

    private static bool IsValid(CardSave? card) => card != null && !string.IsNullOrWhiteSpace(card.Id) &&
        (card.OwnerId is "player" or "ai") && (card.OriginalOwnerId is "player" or "ai") &&
        card.RuntimeInts != null && card.RuntimeStrings != null && card.RuntimeFlags != null;

    private static bool IsValid(List<UnitSave?>? units) => units != null && units.All(unit => unit == null ||
        (!string.IsNullOrWhiteSpace(unit.DefinitionId) && unit.RuntimeInts != null && unit.RuntimeStrings != null && unit.RuntimeFlags != null));
}

public sealed class BattleSave
{
    public string SavedAt { get; set; } = "";
    public int CampaignSlot { get; set; }
    public int StageId { get; set; }
    [JsonIgnore] public bool IsRetiredCampaign => StageId > 0;
    public string RunId { get; set; } = "";
    public int? ActionPointsMaximum { get; set; }
    public Dictionary<string, string>? ResearchLoadout { get; set; }
    public long ElapsedSeconds { get; set; }
    public bool? DummyMode { get; set; }
    [JsonRequired]
    public int Turn { get; set; } = 1;
    public int ActionPoints { get; set; } = BattleState.DefaultActionPoints;
    public bool PlayerDeployedThisTurn { get; set; }
    public bool EnemyDeployedThisTurn { get; set; }
    public int EnemyActionPoints { get; set; } = BattleState.DefaultActionPoints;
    public int PlayerNextTurnBonus { get; set; }
    public int EnemyNextTurnBonus { get; set; }
    public int? PlayerNextTurnActionPointsOverride { get; set; }
    public int? EnemyNextTurnActionPointsOverride { get; set; }
    public bool PlayerZeroNextTurnActionPoints { get; set; }
    public bool EnemyZeroNextTurnActionPoints { get; set; }
    public string LeaderId { get; set; } = "";
    public int LeaderTurns { get; set; }
    public string FreeCardId { get; set; } = "";
    public bool CancelNextEnemyEffect { get; set; }
    public List<string> SelectedDeckIds { get; set; } = [];
    // 对局最初的完整编队。待命区会随部署、死亡和离场变化，不能用于重开。
    public List<string> SelectedHeroIds { get; set; } = [];
    // 自由训练的对局内重开沿用初始对手。旧档和镜像队伍为空。
    public List<string> TrainingOpponentIds { get; set; } = [];
    public List<string> PlayerHeroBagIds { get; set; } = [];
    public List<string> EnemyHeroBagIds { get; set; } = [];
    public List<UnitSave?> PlayerSlots { get; set; } = [];
    public List<UnitSave?> EnemySlots { get; set; } = [];
    [JsonRequired] public DeckSave PlayerDeck { get; set; } = new();
    [JsonRequired] public DeckSave EnemyDeck { get; set; } = new();
    public List<PassiveSave> Passives { get; set; } = [];
    public CardSelectionTransaction? PendingCardSelection { get; set; }
    public Dictionary<string, int> RuntimeInts { get; set; } = [];
    public Dictionary<string, string> RuntimeStrings { get; set; } = [];
    public HashSet<string> RuntimeFlags { get; set; } = [];
}

public sealed class DeckSave
{
    public List<CardSave> Draw { get; set; } = [];
    public List<CardSave> Hand { get; set; } = [];
    public List<CardSave> Discard { get; set; } = [];
    public List<CardSave> Exile { get; set; } = [];
}

public sealed class CardSave
{
    public string InstanceId { get; set; } = "";
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "player";
    public string OriginalOwnerId { get; set; } = "player";
    public int CostModifier { get; set; }
    public int CostOverride { get; set; } = -1;
    public int Cooldown { get; set; }
    public bool Temporary { get; set; }
    public bool ExileAtTurnEnd { get; set; }
    public bool ReturnToOriginalOwnerDiscardAtTurnEnd { get; set; }
    public bool EmergencyUsed { get; set; }
    public bool? FaceUp { get; set; }
    public Dictionary<string, int> RuntimeInts { get; set; } = [];
    public Dictionary<string, string> RuntimeStrings { get; set; } = [];
    public HashSet<string> RuntimeFlags { get; set; } = [];
}

public sealed class UnitSave
{
    public Dictionary<int, StarReward>? StarRewards { get; set; }
    public string DefinitionId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Attack { get; set; }
    public int Exp { get; set; }
    public int Star { get; set; }
    public int? Number { get; set; }
    public int? ExpToStar { get; set; }
    public float? RetaliationRatio { get; set; }
    public int Cooldown { get; set; }
    public string? OriginalType { get; set; }
    public int? OriginalAttack { get; set; }
    public bool CountsForOutcome { get; set; } = true;
    public bool TriggersHeroDeath { get; set; } = true;
    public bool CanAttack { get; set; } = true;
    public bool CanRetaliate { get; set; } = true;
    public bool CardTargetable { get; set; } = true;
    public bool HasAttacked { get; set; }
    public int SkillTurns { get; set; }
    public int TauntTurns { get; set; }
    public int DebuffTurns { get; set; }
    public float ShieldRatio { get; set; }
    public int ShieldTurns { get; set; }
    public int FreeSelfCards { get; set; }
    public int AttackRestore { get; set; }
    public int LinkTurns { get; set; }
    public int GrudgeStacks { get; set; }
    public int GrudgeAttackPenaltyPerStack { get; set; }
    public int CeasefireTurns { get; set; }
    public float DamageTakenMultiplier { get; set; } = 1f;
    public int LinkedEnemy { get; set; } = -1;
    public bool DeathHandled { get; set; }
    public int ExtraAttacksRemaining { get; set; }
    public int ShieldPoints { get; set; }
    public Dictionary<string, int> RuntimeInts { get; set; } = [];
    public Dictionary<string, string> RuntimeStrings { get; set; } = [];
    public HashSet<string> RuntimeFlags { get; set; } = [];
}

public sealed class PassiveSave
{
    public string OwnerId { get; set; } = "player";
    public int SlotIndex { get; set; }
    public CardSave Card { get; set; } = new();
}
