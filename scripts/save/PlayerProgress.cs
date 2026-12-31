using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

public sealed class AcademyProfile
{
    [JsonRequired] public int Version { get; set; } = 1;
    public int Supplies { get; set; } = PlayerProgress.StartingSupplies;
    public HashSet<string> RecruitedCards { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> Claims { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, HeroResearch> Heroes { get; set; } = new(StringComparer.Ordinal);
}

public sealed class HeroResearch
{
    public string Equipped { get; set; } = "";
    public Dictionary<string, int> Ranks { get; set; } = new(StringComparer.Ordinal);
}

public sealed record ResearchBranch(string Id, string Name, string Stat, int FirstRank, int SecondRank)
{
    public int Amount(int rank) => rank switch { 1 => FirstRank, 2 => SecondRank, _ => 0 };
    public string Describe(int rank) => $"{Stat} +{Amount(rank)}";
}

public static class PlayerProgress
{
    public const int StartingSupplies = 24;
    public const int MaxRank = 2;
    private const int MaxSupplies = 999_999;
    private static readonly object SaveLock = new();
    private static readonly string[] AdditionalStarterCodes =
    [
        "TA-001", "TA-004", "TA-013", "TA-014", "TA-016", "TA-017",
        "TP-002", "TP-003", "TP-009", "TP-012", "TP-015",
    ];
    public static IReadOnlyList<ResearchBranch> Branches { get; } =
    [
        new("assault", "突击演练", "上场攻击", 2, 4),
        new("ward", "结界模板", "上场护盾", 16, 28),
        new("vitality", "耐力训练", "上场最大生命", 12, 22),
    ];

    public static AcademyProfile Read()
    {
        lock (SaveLock) return TryRead(out var profile) ? profile : new AcademyProfile { Supplies = 0 };
    }

    public static bool EnsureProfile()
    {
        lock (SaveLock)
        {
            var exists = File.Exists(SavePath);
            return TryRead(out var profile) && (exists || Write(profile));
        }
    }

    public static int CardPrice(CardDefinition card) => card.rarity switch
    {
        <= 1 => 8, 2 => 12, 3 => 18, 4 => 26, _ => 34
    };

    public static HashSet<string> OwnedCards(IEnumerable<CardDefinition> cards, AcademyProfile? profile = null)
    {
        var catalog = cards.ToArray();
        var all = catalog.Select(card => card.id.ToString()).ToHashSet(StringComparer.Ordinal);
        var owned = DeckPresetStore.StarterCards(catalog).ToHashSet(StringComparer.Ordinal);
        owned.UnionWith(catalog.Where(card => AdditionalStarterCodes.Contains(card.design_code)).Select(card => card.id.ToString()));
        owned.UnionWith((profile ?? Read()).RecruitedCards.Where(all.Contains));
        return owned;
    }

    public static bool TryRecruit(string cardId, IEnumerable<CardDefinition> cards, out string message)
    {
        lock (SaveLock)
        {
            var catalog = cards.ToArray();
            var definition = catalog.FirstOrDefault(card => card.id.ToString() == cardId);
            if (definition == null) { message = "该锦囊不在正式目录中。"; return false; }
            if (!TryRead(out var profile)) { message = "养成档案无法读取，购买已取消。"; return false; }
            if (OwnedCards(catalog, profile).Contains(cardId)) { message = "此锦囊已收录。"; return false; }
            var cost = CardPrice(definition);
            if (profile.Supplies < cost) { message = $"还缺 {cost - profile.Supplies} 点学院补给。"; return false; }

            profile.Supplies -= cost;
            profile.RecruitedCards.Add(cardId);
            if (!Write(profile)) { message = "招募未能保存，请重试。"; return false; }
            message = $"已招募「{definition.display_name}」。可在备战中心将它编入卡组。";
            return true;
        }
    }

    public static int ResearchPrice(int rank) => rank switch { 1 => 16, 2 => 28, _ => 0 };

    public static bool TryResearch(HeroDefinition hero, string branchId, out string message)
    {
        lock (SaveLock)
        {
            var branch = FindBranch(branchId);
            if (branch == null) { message = "研发路线无效。"; return false; }
            if (!TryRead(out var profile)) { message = "养成档案无法读取，研发已取消。"; return false; }
            var research = FindOrAddHero(profile, hero.id.ToString());
            var rank = research.Ranks.GetValueOrDefault(branchId) + 1;
            if (rank > MaxRank) { message = "该路线已达到最高阶。"; return false; }
            var cost = ResearchPrice(rank);
            if (profile.Supplies < cost) { message = $"还缺 {cost - profile.Supplies} 点学院补给。"; return false; }

            profile.Supplies -= cost;
            research.Ranks[branchId] = rank;
            if (string.IsNullOrEmpty(research.Equipped)) research.Equipped = branchId;
            if (!Write(profile)) { message = "研发未能保存，请重试。"; return false; }
            message = $"「{hero.display_name}」已完成{branch.Name} {rank} 阶。";
            return true;
        }
    }

    public static bool TryEquip(HeroDefinition hero, string branchId, out string message)
    {
        lock (SaveLock)
        {
            if (!TryRead(out var profile)) { message = "养成档案无法读取，配置已取消。"; return false; }
            var research = FindOrAddHero(profile, hero.id.ToString());
            if (branchId.Length > 0 && (FindBranch(branchId) == null || research.Ranks.GetValueOrDefault(branchId) <= 0))
            {
                message = "先完成该路线的一阶研发。";
                return false;
            }
            research.Equipped = branchId;
            if (!Write(profile)) { message = "配置未能保存，请重试。"; return false; }
            message = branchId.Length == 0 ? "已卸下研发配置。" : $"已配置「{FindBranch(branchId)!.Name}」。";
            return true;
        }
    }

    public static ResearchBranch? FindBranch(string id) => Branches.FirstOrDefault(branch => branch.Id == id);

    public static IReadOnlyDictionary<string, string> ReadResearchLoadout() =>
        Read().Heroes.Where(pair => pair.Value.Equipped.Length > 0)
            .ToDictionary(pair => pair.Key, pair => $"{pair.Value.Equipped}:{pair.Value.Ranks[pair.Value.Equipped]}", StringComparer.Ordinal);

    public static void ApplyResearch(UnitState unit, IReadOnlyDictionary<string, string>? loadout = null)
    {
        if (unit.Definition is not HeroDefinition || unit.RuntimeFlags.Contains("academy_research_applied")) return;
        loadout ??= ReadResearchLoadout();
        if (!loadout.TryGetValue(unit.Id, out var entry)) return;
        var parts = entry.Split(':');
        if (parts.Length != 2 || FindBranch(parts[0]) is not { } branch || !int.TryParse(parts[1], out var rank) || rank is < 1 or > MaxRank) return;

        var boost = branch.Amount(rank);
        switch (branch.Id)
        {
            case "assault": unit.Attack += boost; break;
            case "ward": unit.ShieldPoints += boost; break;
            case "vitality": unit.MaxHp += boost; unit.Hp += boost; break;
        }
        unit.RuntimeFlags.Add("academy_research_applied");
        unit.RuntimeStrings["academy_research"] = $"{branch.Name} {rank} 阶";
    }

    public static string CompleteBattle(string source, string encounterKey, BattleOutcome outcome, int rounds, string? runId = null)
    {
        if (outcome != BattleOutcome.PlayerVictory || string.IsNullOrWhiteSpace(encounterKey)) return "";
        var (firstReward, repeatReward) = source switch
        {
            "story" => (18, 5), "arena" => (12, 6), _ => (0, 0),
        };
        if (firstReward == 0) return "";

        lock (SaveLock)
        {
            if (!TryRead(out var profile)) return "学院补给未记录。养成档案无法读取。";
            var encounter = $"{source}:{encounterKey}";
            if (!string.IsNullOrWhiteSpace(runId) && !profile.Claims.Add($"match:{runId}")) return "";
            var first = profile.Claims.Add($"clear:{encounter}");
            var mastery = rounds is > 0 and <= 3 && profile.Claims.Add($"swift:{encounter}");
            var amount = first ? firstReward : (string.IsNullOrWhiteSpace(runId) ? 0 : repeatReward);
            if (mastery) amount += 4;
            if (amount == 0) return "";
            Credit(profile, amount);
            if (!Write(profile)) return "学院补给未记录。养成档案保存失败。";
            return $"获得 {amount} 点学院补给{(mastery ? "（含三回合内通关奖励）" : "")}。";
        }
    }

    public static bool TryAward(string claimId, int credits, int research = 0)
    {
        if (string.IsNullOrWhiteSpace(claimId) || credits < 0 || research < 0) return false;
        lock (SaveLock)
        {
            if (!TryRead(out var profile)) return false;
            if (!profile.Claims.Add($"award:{claimId}")) return true;
            Credit(profile, (long)credits + research);
            return Write(profile);
        }
    }

    private static string SavePath => Path.Combine(PlayerDataFile.Folder, "academy.json");
    private static void Credit(AcademyProfile profile, long reward) => profile.Supplies = (int)Math.Min(MaxSupplies, profile.Supplies + reward);
    private static HeroResearch FindOrAddHero(AcademyProfile profile, string id)
    {
        if (!profile.Heroes.TryGetValue(id, out var research)) profile.Heroes[id] = research = new();
        return research;
    }
    private static bool Write(AcademyProfile profile) => PlayerDataFile.Write(SavePath, profile, warnOnFailure: false);

    private static bool TryRead(out AcademyProfile profile)
    {
        if (!File.Exists(SavePath))
        {
            profile = Migrate();
            return true;
        }
        var data = PlayerDataFile.Read<AcademyProfile>(SavePath, warnOnFailure: false);
        if (data is not { Version: 1, Supplies: >= 0 and <= MaxSupplies } || data.RecruitedCards == null ||
            data.Claims == null || data.Heroes == null || data.Heroes.Values.Any(hero =>
                hero?.Equipped == null || hero.Ranks == null ||
                hero.Ranks.Any(rank => FindBranch(rank.Key) == null || rank.Value is < 1 or > MaxRank) ||
                (hero.Equipped.Length > 0 && !hero.Ranks.ContainsKey(hero.Equipped))))
        {
            profile = new();
            return false;
        }
        profile = data;
        return true;
    }

    private static AcademyProfile Migrate()
    {
        var profile = new AcademyProfile();
        // Keep old saved decks playable when card ownership is introduced.
        profile.RecruitedCards.UnionWith(DeckPresetStore.LegacyCardIds());
        var cleared = Enumerable.Range(1, LegacyCampaign.SlotCount).Select(LegacyCampaign.ReadSlot)
            .Where(save => save != null).SelectMany(save => save!.ClearedStages).Distinct();
        foreach (var stageId in cleared.Where(id => id is >= 1 and <= LegacyCampaign.StageCount))
        {
            profile.Claims.Add($"clear:story:{stageId}");
            Credit(profile, 18);
        }
        return profile;
    }
}
