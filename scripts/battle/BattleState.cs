using System;
using System.Collections.Generic;
using System.Linq;

public sealed class BattleState
{
    public const int PassiveGateCapacity = 3;
    public const int DefaultActionPoints = 5;
    public sealed record PlacedPassive(string OwnerId, int SlotIndex, CardInstance Card);
    internal const string RestoreStatsOnRound = "restore_stats_on_round";
    internal const string RabbitExplodesOnRound = "rabbit_explodes_on_round";
    internal const string RabbitExplosionDamage = "rabbit_explosion_damage";
    public DeckState PlayerDeck { get; }
    public DeckState EnemyDeck { get; }
    public List<UnitState> PlayerUnits { get; } = [];
    public List<UnitState> EnemyUnits { get; } = [];
    public BattleEventBus Events { get; } = new();
    public Random Random { get; private set; }
    private readonly int _initialSeed;
    public int Turn { get; set; } = 1;
    public int PlayerActionPoints { get; set; } = DefaultActionPoints;
    public int EnemyActionPoints { get; set; } = DefaultActionPoints;
    public int PlayerNextTurnBonus { get; set; }
    public int EnemyNextTurnBonus { get; set; }
    public int? PlayerNextTurnActionPointsOverride { get; set; }
    public int? EnemyNextTurnActionPointsOverride { get; set; }
    public bool PlayerZeroNextTurnActionPoints { get; set; }
    public bool EnemyZeroNextTurnActionPoints { get; set; }
    public int PlayerReserveHeroCount { get; private set; }
    public int EnemyReserveHeroCount { get; private set; }
    public List<PlacedPassive> Passives { get; } = [];
    public PassiveEventContext? CurrentPassiveEvent { get; set; }
    public List<(string OwnerId, int SlotIndex, CardInstance Card)> InvalidatedPassives { get; } = [];
    public List<(string OwnerId, int SlotIndex, UnitState Unit)> PendingSummons { get; } = [];
    public Dictionary<string, int> RuntimeInts { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> RuntimeStrings { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RuntimeFlags { get; } = new(StringComparer.Ordinal);

    // 囚笼约束整方，后部署的英雄也受限。阶段结束后，蓄势等自动结算不受影响。
    public bool HeroActionsRestricted(string owner) => RuntimeFlags.Contains($"restrict_hero_actions:{owner}");
    public void RestrictHeroActions(string owner) => RuntimeFlags.Add($"restrict_hero_actions:{owner}");
    public void EndBattlePhase(string owner) => RuntimeFlags.Remove($"restrict_hero_actions:{owner}");
    public BattleOutcome Outcome { get; private set; } = BattleOutcome.Playing;
    public bool IsFinished => Outcome != BattleOutcome.Playing;
    private readonly UnitState?[] _playerSlotUnits = new UnitState?[5];
    private readonly UnitState?[] _enemySlotUnits = new UnitState?[5];

    public BattleState(DeckState playerDeck, DeckState enemyDeck, int randomSeed = 1)
    {
        PlayerDeck = playerDeck;
        EnemyDeck = enemyDeck;
        _initialSeed = randomSeed;
        Random = new Random(randomSeed);
        PlayerDeck.SetRandom(Random);
        EnemyDeck.SetRandom(Random);
    }

    /// <summary>
    /// Reset the authoritative RNG to a new seed and re-inject into both decks.
    /// This ensures same seed + reset = same random sequence.
    /// </summary>
    public void ResetRandom(int seed)
    {
        Random = new Random(seed);
        PlayerDeck.SetRandom(Random);
        EnemyDeck.SetRandom(Random);
    }

    /// <summary>
    /// Reset RNG to the initial seed passed in constructor.
    /// </summary>
    public void ResetRandom() => ResetRandom(_initialSeed);

    public BattleOutcome EvaluateOutcome()
    {
        if (IsFinished) return Outcome;
        
        bool playerAlive = PlayerUnits.Any(x => x.Alive && x.CountsForOutcome) || PlayerReserveHeroCount > 0;
        bool enemyAlive = EnemyUnits.Any(x => x.Alive && x.CountsForOutcome) || EnemyReserveHeroCount > 0;
        
        if (!playerAlive && !enemyAlive)
        {
            EndBattle(BattleOutcome.Draw);
        }
        else if (!enemyAlive)
        {
            EndBattle(BattleOutcome.PlayerVictory);
        }
        else if (!playerAlive)
        {
            EndBattle(BattleOutcome.EnemyVictory);
        }
        
        return Outcome;
    }

    public void EndBattle(BattleOutcome outcome)
    {
        if (IsFinished || outcome == BattleOutcome.Playing) return;
        Outcome = outcome;
        var amount = outcome == BattleOutcome.PlayerVictory ? 1 : outcome == BattleOutcome.EnemyVictory ? -1 : 0;
        Events.Publish(new BattleEventData(BattleEvent.BattleEnded) { Amount = amount });
    }

    /// <summary>
    /// 设置指定阵营的后备英雄数量。
    /// </summary>
    public void SetReserveHeroCount(string ownerId, int count)
    {
        if (ownerId == "player") PlayerReserveHeroCount = count;
        else if (ownerId == "ai" || ownerId == "enemy") EnemyReserveHeroCount = count;
    }

    /// <summary>
    /// 指定阵营部署一个后备英雄后调用，减少Reserve计数。
    /// </summary>
    public void DecrementReserveHero(string ownerId)
    {
        if (ownerId == "player" && PlayerReserveHeroCount > 0) PlayerReserveHeroCount--;
        else if ((ownerId == "ai" || ownerId == "enemy") && EnemyReserveHeroCount > 0) EnemyReserveHeroCount--;
    }

    /// <summary>
    /// 指定阵营是否仍有存活英雄（场上+后备）。
    /// </summary>
    public bool HasLivingHeroes(string ownerId)
    {
        if (ownerId == "player")
            return PlayerUnits.Any(x => x.Alive && x.CountsForOutcome) || PlayerReserveHeroCount > 0;
        return EnemyUnits.Any(x => x.Alive && x.CountsForOutcome) || EnemyReserveHeroCount > 0;
    }

    /// <summary>
    /// 统一致死结算边界：同步单位状态后评估战斗结果。
    /// 所有致死来源最终都应通过此方法结算。
    /// </summary>
    public BattleOutcome FinalizeDeaths(IEnumerable<UnitState> playerUnits, IEnumerable<UnitState> enemyUnits)
    {
        SynchronizeUnits(playerUnits, enemyUnits);
        return EvaluateOutcome();
    }

    public void ResetOutcome()
    {
        Outcome = BattleOutcome.Playing;
    }

    public void QueueSummon(string ownerId, int slotIndex, UnitState unit) => PendingSummons.Add((ownerId, slotIndex, unit));

    public void SynchronizeUnits(IEnumerable<UnitState> player, IEnumerable<UnitState> enemy)
    {
        PlayerUnits.Clear(); PlayerUnits.AddRange(player);
        EnemyUnits.Clear(); EnemyUnits.AddRange(enemy);
    }

    /// <summary>
    /// 清空所有槽位单位映射。用于重置战斗时确保无残留状态。
    /// </summary>
    public void ClearSlotUnits()
    {
        for (int i = 0; i < 5; i++)
        {
            _playerSlotUnits[i] = null;
            _enemySlotUnits[i] = null;
        }
    }

    /// <summary>
    /// 设置指定阵营指定槽位的单位（用于被动放置验证）。
    /// </summary>
    public void SetSlotUnit(string ownerId, int slotIndex, UnitState? unit)
    {
        if (slotIndex < 0 || slotIndex >= 5) return;
        if (ownerId == "player") _playerSlotUnits[slotIndex] = unit;
        else if (ownerId == "ai" || ownerId == "enemy") _enemySlotUnits[slotIndex] = unit;
    }

    /// <summary>
    /// 获取指定阵营指定槽位的单位。
    /// </summary>
    public UnitState? GetSlotUnit(string ownerId, int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= 5) return null;
        return ownerId == "player" ? _playerSlotUnits[slotIndex] : _enemySlotUnits[slotIndex];
    }

    internal bool SetPassive(string ownerId, int slotIndex, CardInstance card)
    {
        if (Passives.Any(placed => placed.Card.InstanceId == card.InstanceId)) return false;
        if (slotIndex < 0 || slotIndex >= PassiveGateCapacity || Passives.Count(placed => placed.OwnerId == ownerId) >= PassiveGateCapacity || Passives.Exists(placed => placed.OwnerId == ownerId && placed.SlotIndex == slotIndex)) return false;
        Passives.Add(new(ownerId, slotIndex, card)); return true;
    }

    public bool RestorePassive(string ownerId, int slotIndex, CardInstance card)
    {
        if (ownerId is not ("player" or "ai") || card.OwnerId != ownerId ||
            card.Definition.card_kind != CardDefinition.CardKind.Passive) return false;
        if (!SetPassive(ownerId, slotIndex, card)) return false;
        card.Zone = CardInstance.ZoneKind.Set;
        return true;
    }

    public int NextPassiveGateIndex(string ownerId)
    {
        var used = Passives.Where(placed => placed.OwnerId == ownerId).Select(placed => placed.SlotIndex).ToHashSet();
        var index = 0;
        while (used.Contains(index)) index++;
        return index < PassiveGateCapacity ? index : -1;
    }

    // 同一方的多张替身术共用一次机会。已设伏的那张被揭穿后，仍能换另一张再设。
    public string PassiveLimitError(CardInstance card)
    {
        if (card.Definition.handler_key != "SUBSTITUTION") return "";
        if (RuntimeFlags.Contains($"substitution_used:{card.OwnerId}")) return "本局已发动过替身术";
        return Passives.Any(p => p.OwnerId == card.OwnerId && p.Card.Definition.handler_key == "SUBSTITUTION")
            ? "己方战门中已有替身术" : "";
    }

    /// <summary>
    /// 完整验证并放置被动锦囊。先验证所有条件，再提交状态。
    /// 验证手牌、阵营和独立战门。存档恢复使用 RestorePassive，保留已有的状态和计数。
    /// </summary>
    public bool TryPlacePassive(string ownerId, int slotIndex, CardInstance card, out string error)
    {
        error = "";
        if (card == null) { error = "卡牌不能为空"; return false; }
        if (card.Definition.card_kind != CardDefinition.CardKind.Passive) { error = "该锦囊不是被动类型"; return false; }
        if (ownerId is not ("player" or "ai") || card.OwnerId != ownerId) { error = "锦囊归属与放置阵营不匹配"; return false; }
        if (!card.CanPlay) { error = "该锦囊尚在冷却中"; return false; }
        error = PassiveLimitError(card);
        if (error.Length != 0) return false;
        if (Passives.Any(placed => placed.Card.InstanceId == card.InstanceId)) { error = "该锦囊已在战门中"; return false; }
        
        // 验证卡在对应Deck的Hand中
        var deck = (ownerId == "player") ? PlayerDeck : EnemyDeck;
        if (!deck.Hand.Contains(card)) { error = "锦囊不在手牌中"; return false; }
        
        // 被动牌使用独立战门。slotIndex 是战门内稳定的放置顺序，不再指向英雄槽。
        if (slotIndex < 0 || slotIndex >= PassiveGateCapacity) { error = $"战门最多放置 {PassiveGateCapacity} 张伏牌"; return false; }
        if (Passives.Count(placed => placed.OwnerId == ownerId) >= PassiveGateCapacity) { error = $"战门最多放置 {PassiveGateCapacity} 张伏牌"; return false; }
        if (Passives.Exists(placed => placed.OwnerId == ownerId && placed.SlotIndex == slotIndex)) { error = "该战门位置已被占用"; return false; }
        
        // 牌回洗后再次设置，上一轮的计数、记录和强化不能延续。
        card.RuntimeFlags.Remove("chain_enhanced");
        card.RuntimeStrings.Remove("mirror_instance");
        card.RuntimeInts.Remove("corrosion_count");
        card.RuntimeInts.Remove("last_passive_turn");
        if (card.Definition.handler_key == "DELAYED_FUSE") card.RuntimeInts["latent"] = 2;
        Passives.Add(new(ownerId, slotIndex, card));
        return true;
    }

    /// <summary>
    /// 验证后放置被动（无输出错误信息版本）。
    /// </summary>
    public bool TryPlacePassive(string ownerId, int slotIndex, CardInstance card)
        => TryPlacePassive(ownerId, slotIndex, card, out _);

    public void RemovePassive(CardInstance card) => Passives.RemoveAll(placed => placed.Card == card);
    public bool PreventsDiscard(string ownerId) => Passives.Any(placed => placed.OwnerId == ownerId && placed.Card.Definition.handler_key == "PREVENT_DISCARD");

    public int PendingUndermine(string targetOwnerId) => RuntimeInts.GetValueOrDefault($"undermine:{targetOwnerId}");
    internal bool TryArmUndermine(string targetOwnerId, int count) => RuntimeInts.TryAdd($"undermine:{targetOwnerId}", count);

    // 仅由每回合的正常抽牌窗口调用。即使没抽到牌也消耗预埋，额外抽牌和补牌不进入此处。
    // null 表示没有预埋，0 表示本次预埋已失效。
    internal int? ResolveOpeningUndermine(DeckState target, IReadOnlyList<CardInstance> drawn)
    {
        if (!RuntimeInts.Remove($"undermine:{target.OwnerId}", out int count)) return null;
        if (drawn.Count == 0 || PreventsDiscard(target.OwnerId)) return 0;
        var available = drawn.Where(target.Hand.Contains).ToList();
        int amount = Math.Min(count, available.Count);
        for (int i = 0; i < amount; i++)
        {
            int index = Random.Next(available.Count);
            target.Discard(available[index]);
            available.RemoveAt(index);
        }
        return amount;
    }

    public IEnumerable<PlacedPassive> MatchingPassives(string ownerId, string eventKey)
    {
        // 复活先于最终防线。揭穿按设置时间选择一张，战门补位后槽号不代表先后。
        var matches = Passives.Where(p => p.OwnerId == ownerId && p.Card.Definition.trigger_keys.Contains(eventKey));
        if (eventKey == "PASSIVE_SET")
        {
            var oldest = matches.FirstOrDefault(p => p.Card.Definition.handler_key == "COUNTER_PASSIVE_SET");
            matches = matches.Where(p => p.Card.Definition.handler_key != "COUNTER_PASSIVE_SET" || p == oldest);
        }
        return matches.OrderBy(p => p.Card.Definition.handler_key == "FINAL_DEFENSE").ThenBy(p => p.SlotIndex);
    }

    public int NextActiveCostIncrease(string ownerId) => RuntimeInts.GetValueOrDefault($"next_active_cost:{ownerId}");
    public void IncreaseNextActiveCost(string ownerId, int amount) =>
        RuntimeInts[$"next_active_cost:{ownerId}"] = NextActiveCostIncrease(ownerId) + amount;
    public void ConsumeNextActiveCostIncrease(string ownerId) => RuntimeInts.Remove($"next_active_cost:{ownerId}");

    // 支付前只报价。效果可能修改行动点、免费次数或刷新连环计，结算后不能再从牌面倒推。
    internal readonly record struct CardPrice(int Pay, bool SpendChain = false, bool DrawAfter = false);
    internal CardPrice QuoteCardCost(CardInstance card, string owner, int ap, bool free, bool upgradedCurse)
    {
        int cost = card.CurrentCost(ap, DefaultActionPoints);
        var definition = card.Definition;
        if (definition.cost_mode is "VARIABLE_AP" or "ALL_CURRENT") return new(cost);
        if (definition.card_kind != CardDefinition.CardKind.Active) return new(free ? 0 : cost);
        if (definition.handler_key == "BACKLASH_CURSE" && upgradedCurse && card.RuntimeCostOverride < 0) cost++;
        int beforeChain = free ? 0 : Math.Max(0, cost + NextActiveCostIncrease(owner));
        int reduction = RuntimeInts.GetValueOrDefault($"chain:{owner}");
        return new(Math.Max(0, beforeChain - reduction), reduction > 0, reduction > 0 && beforeChain == 0);
    }

    internal void CommitActiveCost(string owner, CardPrice price, bool renewedChain)
    {
        RuntimeFlags.Remove($"mirage_fee:{owner}");
        ConsumeNextActiveCostIncrease(owner);
        if (!price.SpendChain || renewedChain) return;
        RuntimeInts.Remove($"chain:{owner}");
        RuntimeInts.Remove($"chain_keep:{owner}");
    }

    public void AdvanceTurn()
    {
        Turn++;
        // 临时牌在持有者的 DiscardRemainingHand 处理。反制时新获得的牌须保留到自己的行动回合。
        ReturnTemporaryCards(PlayerDeck, EnemyDeck); ReturnTemporaryCards(EnemyDeck, PlayerDeck);
        ResolveRoundDeadlines(PlayerUnits);
        ResolveRoundDeadlines(EnemyUnits);
    }

    private void ResolveRoundDeadlines(List<UnitState> side)
    {
        foreach (var unit in side)
        {
            if (unit.RuntimeInts.TryGetValue(RestoreStatsOnRound, out var restoreAt) && restoreAt <= Turn)
            {
                if (unit.OriginalType != null) unit.Type = unit.OriginalType;
                if (unit.OriginalAttack.HasValue) unit.Attack = unit.OriginalAttack.Value;
                unit.OriginalType = null;
                unit.OriginalAttack = null;
                unit.RuntimeInts.Remove(RestoreStatsOnRound);
            }

            if (!unit.RuntimeInts.TryGetValue(RabbitExplodesOnRound, out var explodeAt) || explodeAt > Turn) continue;
            unit.RuntimeInts.Remove(RabbitExplodesOnRound);
            unit.RuntimeInts.Remove(RabbitExplosionDamage, out var damage);
            if (!unit.Alive) continue;
            unit.Hp = 0;
            foreach (var target in side.Where(target => target.Alive && target.CountsForOutcome))
                DamageResolution.Apply(new(unit, target, null, damage, "RABBIT_EXPLOSION"), DamageResolution.ModifyNormalDamage(target, damage, Turn));
        }
    }
    private static void ReturnTemporaryCards(DeckState current, DeckState original)
    {
        foreach (var card in current.Hand.FindAll(card => card.ReturnToOriginalOwnerDiscardAtTurnEnd && card.OriginalOwnerId == original.OwnerId))
        {
            if (card.IsTemporaryCopy || card.ExileAtTurnEnd) current.Exile(card);
            else { current.Hand.Remove(card); original.ReceiveToDiscard(card); }
        }
    }
}
