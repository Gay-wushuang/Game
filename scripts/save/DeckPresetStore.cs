using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public sealed class DeckPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> CardIds { get; set; } = [];
    public List<string> HeroIds { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

public static class DeckPresetStore
{
    public const int ActiveCount = 10;
    public const int PassiveCount = 5;
    public const int MaxCustomPresets = 8;
    public const string StarterId = "starter";
    private static readonly string[] StarterCodes =
    [
        "TA-002", "TA-003", "TA-005", "TA-006", "TA-007", "TA-010", "TA-012", "TA-015", "TA-022", "TA-027",
        "TP-001", "TP-004", "TP-007", "TP-008", "TP-010",
    ];

    internal static DeckPreset? EditingPreset { get; set; }

    internal static List<string> StarterCards(IEnumerable<CardDefinition> cards) =>
        cards.Where(card => StarterCodes.Contains(card.design_code)).Select(card => card.id.ToString()).ToList();

    public static DeckPreset Starter(IEnumerable<CardDefinition> cards, ICollection<string>? heroIds = null) => new()
    {
        Id = StarterId,
        Name = "学院初始卡组",
        CardIds = StarterCards(cards),
        HeroIds = TrainingContent.Catalog().TeamIds(heroIds),
    };

    public static bool IsValid(IEnumerable<CardDefinition> cards, ICollection<string> ids)
    {
        if (ids.Count != ActiveCount + PassiveCount || ids.Distinct().Count() != ids.Count) return false;
        var selected = cards.Where(card => ids.Contains(card.id.ToString())).ToList();
        return selected.Count(card => card.card_kind == CardDefinition.CardKind.Active) == ActiveCount &&
            selected.Count(card => card.card_kind == CardDefinition.CardKind.Passive) == PassiveCount;
    }

    public static List<DeckPreset> All(IEnumerable<CardDefinition> cards)
    {
        var saved = Read();
        return [Starter(cards, saved.StarterHeroIds), ..saved.Presets];
    }
    internal static IEnumerable<string> LegacyCardIds() => Read().Presets.SelectMany(deck => deck.CardIds);

    public static bool IsPlayable(IEnumerable<CardDefinition> cards, ICollection<string> ids)
    {
        var catalog = cards.ToArray();
        return IsValid(catalog, ids) && ids.All(PlayerProgress.OwnedCards(catalog).Contains);
    }

    public static DeckPreset Active(IEnumerable<CardDefinition> cards)
    {
        var saved = Read();
        return saved.Presets.FirstOrDefault(deck => deck.Id == saved.ActiveId && IsPlayable(cards, deck.CardIds))
            ?? Starter(cards, saved.StarterHeroIds);
    }

    public static bool Use(string id, IEnumerable<CardDefinition> cards, ICollection<string>? heroIds = null)
    {
        if (!TryRead(out var saved)) return false;
        var deck = saved.Presets.FirstOrDefault(preset => preset.Id == id);
        if (id != StarterId && (deck == null || !IsPlayable(cards, deck.CardIds))) return false;
        if (heroIds != null)
        {
            if (!TrainingContent.Catalog().IsValidTeam(heroIds)) return false;
            if (id == StarterId) saved.StarterHeroIds = [..heroIds];
            else if (deck != null && !deck.HeroIds.SequenceEqual(heroIds))
            {
                deck.HeroIds = [..heroIds];
                deck.UpdatedAt = DateTimeOffset.Now;
            }
        }
        saved.ActiveId = id;
        return Write(saved);
    }

    public static bool Save(DeckPreset preset, IEnumerable<CardDefinition> cards)
    {
        var name = preset.Name.Trim();
        if (name.Length is < 1 or > 20 || !IsPlayable(cards, preset.CardIds) || preset.Id == StarterId ||
            !TrainingContent.Catalog().IsValidTeam(preset.HeroIds)) return false;
        if (!TryRead(out var saved)) return false;
        var index = saved.Presets.FindIndex(deck => deck.Id == preset.Id);
        if (index < 0 && saved.Presets.Count >= MaxCustomPresets) return false;
        var copy = new DeckPreset
        {
            Id = index < 0 ? Guid.NewGuid().ToString("N") : preset.Id,
            Name = name,
            CardIds = [..preset.CardIds],
            HeroIds = [..preset.HeroIds],
            UpdatedAt = DateTimeOffset.Now,
        };
        if (index < 0) saved.Presets.Add(copy);
        else saved.Presets[index] = copy;
        return Write(saved);
    }

    public static bool Delete(string id)
    {
        if (!TryRead(out var saved)) return false;
        if (!PlayerProgress.EnsureProfile()) return false;
        if (saved.Presets.RemoveAll(deck => deck.Id == id) == 0) return false;
        if (saved.ActiveId == id) saved.ActiveId = StarterId;
        return Write(saved);
    }

    private static string Path => System.IO.Path.Combine(PlayerDataFile.Folder, "decks.json");
    private static SavedDecks Read() => TryRead(out var saved) ? saved : new();

    private static bool TryRead(out SavedDecks saved)
    {
        saved = new();
        if (!File.Exists(Path)) return true;
        var data = PlayerDataFile.Read<SavedDecks>(Path);
        if (data?.Presets == null || data.Presets.Any(preset =>
                preset?.Name == null || preset.CardIds == null || string.IsNullOrWhiteSpace(preset.Id)))
            return false;
        var catalog = TrainingContent.Catalog();
        foreach (var preset in data.Presets)
            if (!catalog.IsValidTeam(preset.HeroIds)) preset.HeroIds = catalog.TeamIds();
        saved = data;
        return true;
    }
    private static bool Write(SavedDecks saved) => PlayerDataFile.Write(Path, saved);

    private sealed class SavedDecks
    {
        public string ActiveId { get; set; } = StarterId;
        public List<string> StarterHeroIds { get; set; } = [];
        public List<DeckPreset> Presets { get; set; } = [];
    }
}
