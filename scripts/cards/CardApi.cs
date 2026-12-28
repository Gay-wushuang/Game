using System;
using System.Collections.Generic;
using System.Linq;

public sealed class CardApi(CardExecutionContext context)
{
    private static readonly HashSet<string> SupportedHandlers = new(StringComparer.Ordinal)
    {
        "STEAL_TEMPORARY", "STAR_UP", "HEAL_PERCENT", "CANCEL_NEXT_ACTIVE", "DEAL_DAMAGE",
        "APPLY_SHIELD", "DISCARD_DRAW_AP", "CONSUME_AP_REFUND_NEXT", "APPLY_DAMAGE_ATTACK_BUFF",
        "EXTRA_ATTACK_BUFF", "CONSUME_AP_DRAW_REFUND", "APPLY_GRUDGE", "SELECT_FROM_PILES", "SILENCE",
        "TRUE_DAMAGE", "CANCEL_DAMAGE", "ONGOING_SHIELD", "COUNTER_PASSIVE_SET", "REVIVE_WITH_PENALTY",
        "HARD_CHOICE", "INCREASE_NEXT_COST", "EMERGENCY_DRAW", "CANCEL_DRAW", "REDIRECT_ATTACK",
        "RESTRICT_HERO_ACTIONS", "PREVENT_DISCARD", "DRAW_ON_PLACE_AND_NEXT", "GAMBLE_AP",
        "COPY_AND_EXPIRE", "SUMMON_DELAYED_RABBIT"
    };

    public static bool SupportsHandler(string handler) => SupportedHandlers.Contains(handler) || ExpansionActiveEffects.Handlers.Contains(handler) || ExpansionPassiveEffects.Handlers.Contains(handler);

    public CardExecutionContext Context { get; } = context;
    private System.Collections.Generic.List<UnitState> FriendlyUnits => Context.OwnerDeck.OwnerId == "player" ? Context.State.PlayerUnits : Context.State.EnemyUnits;
    private System.Collections.Generic.List<UnitState> OpposingUnits => Context.OwnerDeck.OwnerId == "player" ? Context.State.EnemyUnits : Context.State.PlayerUnits;

    public int DamageTarget(int amount) => DealDamage(Context.Target, amount);

    internal int DealDamage(UnitState? target, int amount, string tag = "NORMAL")
    {
        if (target?.Alive != true || amount <= 0) return 0;
        bool direct = tag == "TRUE";
        if (!direct)
        {
            var before = new BattleEventData(BattleEvent.BeforeDamage) { Source = Context.Source, Target = target, Card = Context.Card, Amount = amount, DamageTag = tag };
            Context.State.Events.Publish(before);
            if (before.Cancelled || !target.Alive) return 0;
            amount = before.Amount;
        }
        var result = Context.ApplyDamage(new(Context.Source, target, Context.Card, amount, tag, BypassShield: direct),
            direct ? amount : DamageResolution.ModifyNormalDamage(target, amount, Context.State.Turn));
        if (result.Cancelled) return 0;
        var applied = result.FinalHpDamage;
        Context.State.Events.Publish(new(BattleEvent.AfterDamage) { Source = Context.Source, Target = target, Card = Context.Card, Amount = applied, FinalHpDamage = applied, DamageTag = tag });
        if (!target.Alive && target.TriggersHeroDeath) Context.State.Events.Publish(new(BattleEvent.HeroDefeated) { Source = Context.Source, Target = target, Card = Context.Card, DamageTag = tag });
        return applied;
    }

    public int HealTarget(int amount)
    {
        var target = Context.Target; if (target?.Alive != true) return 0;
        var applied = Math.Min(Math.Max(0, amount), target.MaxHp - target.Hp); target.Hp += applied; return applied;
    }

    public void AddTargetAttack(int amount) { if (Context.Target?.Alive == true) Context.Target.Attack = Math.Max(0, Context.Target.Attack + amount); }
    public void AddTargetExp(int amount) { if (Context.Target?.Alive == true) Context.Target.Exp = Math.Max(0, Context.Target.Exp + amount); }
    public int Draw(int count) => count <= 0 ? 0 : Context.Draw(count).Count;
    public void Cancel() => Context.Cancelled = true;

    public void ZeroOtherHandCosts()
    {
        foreach (var card in Context.OwnerDeck.Hand.Where(card => card != Context.Card)) card.RuntimeCostModifier = -card.Definition.action_cost;
    }

    public int DiscardOtherHand()
    {
        if (Context.State.PreventsDiscard(Context.OwnerDeck.OwnerId)) return 0;
        var cards = Context.OwnerDeck.Hand.Where(card => card != Context.Card).ToList();
        foreach (var card in cards) Context.OwnerDeck.Discard(card);
        return cards.Count;
    }

    public int DiscardOpponentHand(int count)
    {
        if (Context.State.PreventsDiscard(Context.OpponentDeck.OwnerId)) return 0;
        var amount = Math.Min(Math.Max(0, count), Context.OpponentDeck.Hand.Count);
        for (var index = 0; index < amount; index++) Context.OpponentDeck.Discard(Context.OpponentDeck.Hand[Context.State.Random.Next(Context.OpponentDeck.Hand.Count)]);
        return amount;
    }

    public bool StealRandomOpponentCard()
    {
        if (Context.OpponentDeck.Hand.Count == 0) return false;
        var original = Context.OpponentDeck.Hand[Context.State.Random.Next(Context.OpponentDeck.Hand.Count)];
        DiscardByEffect(Context, Context.OpponentDeck, original);
        AddTemporaryCopy(Context, original);
        return true;
    }

    internal static void DiscardByEffect(CardExecutionContext c, DeckState deck, CardInstance held)
    {
        if (c.State.PreventsDiscard(deck.OwnerId) || !deck.Hand.Contains(held)) return;
        if (held.IsTemporaryCopy || held.ExileAtTurnEnd) deck.Exile(held);
        else deck.Discard(held);
    }

    internal static void AddTemporaryCopy(CardExecutionContext c, CardInstance original)
    {
        var copy = new CardInstance(original.Definition, c.OwnerDeck.OwnerId)
        {
            Zone = CardInstance.ZoneKind.Hand, FaceUp = c.OwnerDeck.OwnerId == "player",
            RuntimeCostOverride = 0, ExileAtTurnEnd = true, IsTemporaryCopy = true
        };
        if (c.OwnerDeck.Hand.Count >= DeckState.HandLimit) c.OwnerDeck.Exile(copy);
        else c.OwnerDeck.Hand.Add(copy);
    }

    public void PrepayAllActionPointsAndDiscardOpponent()
    {
        var isPlayer = Context.OwnerDeck.OwnerId == "player";
        var paid = isPlayer ? Context.State.PlayerActionPoints : Context.State.EnemyActionPoints;
        DiscardOpponentHand(Math.Max(0, paid - 1));
        if (isPlayer) { Context.State.PlayerActionPoints = 0; Context.State.PlayerNextTurnBonus += paid; }
        else { Context.State.EnemyActionPoints = 0; Context.State.EnemyNextTurnBonus += paid; }
    }

    public void RandomCrossAttack()
    {
        var allies = Context.State.PlayerUnits.Where(unit => unit.Alive).ToList(); var enemies = Context.State.EnemyUnits.Where(unit => unit.Alive).ToList();
        if (allies.Count == 0 || enemies.Count == 0) return;
        var ally = allies[Context.State.Random.Next(allies.Count)]; var enemy = enemies[Context.State.Random.Next(enemies.Count)];
        if (Context.State.Random.NextDouble() < .5) enemy.Hp = Math.Max(0, enemy.Hp - ally.Attack); else ally.Hp = Math.Max(0, ally.Hp - enemy.Attack);
    }

    public void TemporarilyRandomizeOpponentClass()
    {
        var living = OpposingUnits.Where(unit => unit.Alive).ToList(); if (living.Count == 0) return;
        var target = living[Context.State.Random.Next(living.Count)];
        // 首次临时修改时记录原始 Type，避免嵌套效果后恢复到中间状态。
        if (target.OriginalType == null) target.OriginalType = target.Type;
        var classes = new[] { "先锋", "刺客", "斥候", "祭司" };
        target.Type = classes[Context.State.Random.Next(classes.Length)];
        target.RuntimeInts[BattleState.RestoreStatsOnRound] = Context.State.Turn + 1;
    }

    public void TemporarilySwapOpposingStats()
    {
        var friendly = FriendlyUnits.Where(unit => unit.Alive).ToList(); var opposing = OpposingUnits.Where(unit => unit.Alive).ToList(); if (friendly.Count == 0 || opposing.Count == 0) return;
        var first = friendly[Context.State.Random.Next(friendly.Count)]; var second = opposing[Context.State.Random.Next(opposing.Count)];
        // 首次临时修改时记录双方最初的 Type / Attack，避免嵌套效果后恢复到中间状态。
        if (first.OriginalType == null) first.OriginalType = first.Type;
        if (first.OriginalAttack == null) first.OriginalAttack = first.Attack;
        if (second.OriginalType == null) second.OriginalType = second.Type;
        if (second.OriginalAttack == null) second.OriginalAttack = second.Attack;
        // 先缓存原始值，再交换，避免直接赋值导致 second 被覆盖
        var firstType = first.Type; var firstAttack = first.Attack;
        first.Type = second.Type; first.Attack = second.Attack;
        second.Type = firstType; second.Attack = firstAttack;
        first.RuntimeInts[BattleState.RestoreStatsOnRound] = Context.State.Turn + 1;
        second.RuntimeInts[BattleState.RestoreStatsOnRound] = Context.State.Turn + 1;
    }

    public int DamageRandomEnemy(int amount)
    {
        var living = OpposingUnits.Where(unit => unit.Alive).ToList(); if (living.Count == 0) return 0;
        var target = living[Context.State.Random.Next(living.Count)];
        var redirected = new CardExecutionContext { State = Context.State, Card = Context.Card, OwnerDeck = Context.OwnerDeck, OpponentDeck = Context.OpponentDeck, Source = Context.Source, Target = target, Log = Context.Log };
        return new CardApi(redirected).DamageTarget(amount);
    }

    public void SetTargetStar(int amount) { if (Context.Target?.Alive == true) Context.Target.Star = Math.Min(6, Context.Target.Star + amount); }
    public void SetTargetShield(float ratio, int turns) { if (Context.Target?.Alive == true) { Context.Target.ShieldRatio = ratio; Context.Target.ShieldTurns = turns; } }
    public void SetLinkTurns(int turns) { if (Context.Source != null) Context.Source.LinkTurns = turns; if (Context.Target != null) Context.Target.LinkTurns = turns; }
    public void SetTargetDamageMultiplier(float multiplier) { if (Context.Target?.Alive == true) Context.Target.DamageTakenMultiplier = multiplier; }
    public void AddGrudgeStacksToOpponents(int stacks) { foreach (var unit in OpposingUnits.Where(unit => unit.Alive)) unit.GrudgeStacks += stacks; }
    public void SetCeasefireOnOpponents(int turns) { foreach (var unit in OpposingUnits.Where(unit => unit.Alive)) unit.CeasefireTurns = turns; }
    public void IncreaseNextEnemyCardCost(int amount) { foreach (var held in Context.OpponentDeck.Hand) held.RuntimeCostModifier += amount; }
    public int RefillHand(int targetCount) => Draw(Math.Max(0, targetCount - Context.OwnerDeck.Hand.Count));
    public void SetRandomActionPoints()
    {
        // 规则：50% 恢复当前回合至上限，50% 独立标记下回合行动力归零。
        var isPlayer = Context.OwnerDeck.OwnerId == "player";
        var rng = Context.State.Random;
        if (rng.Next(2) == 0)
        {
            // 50%：恢复当前回合至上限
            if (isPlayer) Context.State.PlayerActionPoints = BattleState.DefaultActionPoints;
            else Context.State.EnemyActionPoints = BattleState.DefaultActionPoints;
        }
        else
        {
            if (isPlayer) Context.State.PlayerZeroNextTurnActionPoints = true;
            else Context.State.EnemyZeroNextTurnActionPoints = true;
        }
    }
    public void CounterPassiveSet()
    {
        if (Context.State.CurrentPassiveEvent is not { SubjectCard: CardInstance subject }) return;
        var placed = Context.State.Passives.FirstOrDefault(p => p.Card == subject && p.OwnerId != Context.OwnerDeck.OwnerId);
        if (placed == null) return;
        Context.State.RemovePassive(subject);
        Context.State.InvalidatedPassives.Add((placed.OwnerId, placed.SlotIndex, subject));
        ApplyExposePenalty(subject.Definition, placed.OwnerId);
    }
    public int RedirectToAdjacent()
    {
        var ctx = Context.State.CurrentPassiveEvent; if (ctx == null || ctx.AttackTargetSlot < 0) return -1;
        var candidates = ctx.AliveAllySlots.Where(slot => slot != ctx.AttackTargetSlot).ToList();
        if (candidates.Count == 0) return -1;
        if (candidates.Contains(ctx.RedirectSlot)) return ctx.RedirectSlot;
        ctx.RedirectSlot = candidates[Context.State.Random.Next(candidates.Count)];
        return ctx.RedirectSlot;
    }
    public void CopyResolvedCard()
    {
        var subject = Context.State.CurrentPassiveEvent?.SubjectCard;
        if (subject == null || subject.IsTemporaryCopy || subject.Definition.card_kind != CardDefinition.CardKind.Active) return;
        AddTemporaryCopy(Context, subject);
    }
    public void SummonDelayedRabbit()
    {
        var ctx = Context.State.CurrentPassiveEvent;
        var slotIndex = ctx?.SubjectSlotIndex ?? -1;
        if (slotIndex < 0) return;
        var card = Context.Card.Definition;
        var ownerId = ctx?.SubjectOwnerId ?? "ai";
        var rabbit = new UnitState
        {
            Name = "兔子", Type = "无职业", Hp = 30, MaxHp = 30, Attack = 0, Star = 0,
            CanAttack = false, CanRetaliate = false, CardTargetable = false, CountsForOutcome = false, TriggersHeroDeath = false
        };
        rabbit.RuntimeInts[BattleState.RabbitExplodesOnRound] = Context.State.Turn + Math.Max(1, Param(card, "delay_rounds", 3)) + (ownerId == "player" ? 1 : 0);
        rabbit.RuntimeInts[BattleState.RabbitExplosionDamage] = Param(card, "damage", 25);
        Context.State.QueueSummon(ownerId, slotIndex, rabbit);
    }
    public void ReviveTargetReducedMaxHp()
    {
        if (Context.Target == null || Context.Target.Alive) return;
        Context.Target.MaxHp = Math.Max(1, (int)Math.Floor(Context.Target.MaxHp * .8));
        Context.Target.Hp = Context.Target.MaxHp;
    }
    public void FreeUnansweredAttack(int amount) => DamageRandomEnemy(amount);
    public int GetSourceAttack() => Context.Source?.Attack ?? Context.Target?.Attack ?? 0;
    public int GetTargetStar() => Context.Target?.Star ?? 0;
    public int GetCardParamInt(string key, int fallback = 0) => Param(Context.Card.Definition, key, fallback);
    public float GetCardParamFloat(string key, float fallback = 0f)
    {
        var def = Context.Card.Definition;
        if (def.effect_params.TryGetValue(key, out Godot.Variant value) && value.VariantType == Godot.Variant.Type.Float) return value.AsSingle();
        return fallback;
    }

    internal static float ParamFloat(CardDefinition card, string key, float fallback) => card.effect_params.TryGetValue(key, out Godot.Variant value) && value.VariantType == Godot.Variant.Type.Float ? value.AsSingle() : fallback;

    internal static int Round(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);
    internal static bool Eligible(UnitState? unit) => unit is { Alive: true, CardTargetable: true, CountsForOutcome: true };

    // 付款和动画前检查稳定实例 ID。空的选择事务和没有选择事务的自动结算应区别处理。
    internal static bool MeetsMinimumAp(CardInstance card, int available) =>
        card.IsTemporaryCopy || card.Definition.cost_mode is not ("VARIABLE_AP" or "ALL_CURRENT")
        || available >= Param(card.Definition, "minimum_x", 1);

    public static bool ValidateActive(CardExecutionContext c, out string error)
    {
        var card = c.Card.Definition;
        var friends = c.OwnerDeck.OwnerId == "player" ? c.State.PlayerUnits : c.State.EnemyUnits;
        var foes = c.OwnerDeck.OwnerId == "player" ? c.State.EnemyUnits : c.State.PlayerUnits;
        var ap = c.OwnerDeck.OwnerId == "player" ? c.State.PlayerActionPoints : c.State.EnemyActionPoints;
        var pick = c.Selection;
        if (card.card_kind != CardDefinition.CardKind.Active || !c.Card.CanPlay || c.Card.OwnerId != c.OwnerDeck.OwnerId)
            error = "该锦囊当前不能使用";
        else if (pick != null && (!pick.IsComplete || pick.OwnerId != c.OwnerDeck.OwnerId ||
            (pick.CardInstanceId.Length > 0 && pick.CardInstanceId != c.Card.InstanceId) ||
            (pick.SourceSlot >= 0 && c.State.GetSlotUnit(pick.OwnerId, pick.SourceSlot) != c.Source)))
            error = "选择已失效，请重新选择";
        else if (card.components.Source.Selector == "SELECTED_ALLY" &&
                 (!Eligible(c.Source) || !friends.Contains(c.Source!)))
            error = "请指定一名存活的我方英雄作为使用者";
        else if (card.target_kind == CardDefinition.TargetKind.AllyHero &&
                 (!Eligible(c.Target) || !friends.Contains(c.Target!) ||
                  (card.components.Source.Selector == "SELECTED_ALLY" && c.Target != c.Source)))
            error = "请选择一名存活的我方英雄";
        else if (card.target_kind is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair &&
                 (!Eligible(c.Target) || !foes.Contains(c.Target!)))
            error = "请选择一名存活的敌方英雄";
        else if (!MeetsMinimumAp(c.Card, ap))
            error = "至少需要 1 点行动点";
        else if (card.handler_key == "STAR_UP" && c.Target?.Star >= 6)
            error = "该英雄已达到 6 星";
        else if (card.handler_key is "DISCARD_DRAW_AP" or "SELECT_FROM_PILES")
            error = SelectBaseCards(c, out _) ? "" : "选择的卡牌已失效，或数量不符合要求";
        else error = ExpansionActiveEffects.ValidationError(c);
        return error.Length == 0;
    }

    internal static bool SelectCards(CardExecutionContext c, IEnumerable<CardInstance> pool,
        int minimum, int maximum, bool distinctDefinitions, out List<CardInstance> chosen)
    {
        chosen = [];
        var available = pool.Where(item => item != c.Card).ToList();
        if (c.Selection == null)
        {
            // 无交互的对局按给定顺序选牌，玩家提交的实例无效时绝不擅自换牌。
            if (distinctDefinitions) available = available.DistinctBy(item => item.Definition.id.ToString()).ToList();
            chosen = available.Take(maximum).ToList();
            return chosen.Count >= minimum;
        }
        var ids = c.Selection.SelectedCardIds;
        if (ids.Count < minimum || ids.Count > maximum || ids.Distinct().Count() != ids.Count) return false;
        foreach (var id in ids)
        {
            var candidate = available.Find(item => item.InstanceId == id);
            if (candidate == null || distinctDefinitions && chosen.Any(item => item.Definition.id == candidate.Definition.id)) return false;
            chosen.Add(candidate);
        }
        return true;
    }

    private static bool SelectBaseCards(CardExecutionContext c, out List<CardInstance> chosen)
    {
        var deck = c.OwnerDeck;
        if (c.Card.Definition.handler_key == "DISCARD_DRAW_AP")
        {
            int count = Math.Min(Param(c.Card.Definition, "discard_up_to", 3), deck.Hand.Count(item => item != c.Card));
            return SelectCards(c, deck.Hand, count, count, false, out chosen);
        }
        int capacity = Math.Min(Param(c.Card.Definition, "count", 2), DeckState.HandLimit - deck.Hand.Count);
        return SelectCards(c, deck.DrawPile.Concat(deck.DiscardPile), 1, capacity, true, out chosen);
    }

    public static void EndOwnTurnBuffs(UnitState unit)
    {
        if (unit.RuntimeInts.Remove("shared_fate_bonus", out var fate)) unit.DamageTakenMultiplier = 1f;
        unit.RuntimeInts.Remove("sword_bonus", out var sword);
        unit.Attack = Math.Max(0, unit.Attack - fate - sword);
        unit.ExtraAttacksRemaining = 0;
    }

    private static void ApplyGrudge(UnitState unit, CardDefinition card)
    {
        // 以未施加临时数值修正前的攻击为基准，每层只记录实际扣除量，避免零攻击时越还越多。
        var stats = unit.RuntimeInts;
        var loss = stats.GetValueOrDefault("grudge_loss", unit.GrudgeStacks * unit.GrudgeAttackPenaltyPerStack);
        var baseline = unit.Attack + loss + unit.AttackRestore + stats.GetValueOrDefault("coercion_attack_loss")
            - stats.GetValueOrDefault("shared_fate_bonus") - stats.GetValueOrDefault("sword_bonus")
            - stats.GetValueOrDefault("charge_bonus") - stats.GetValueOrDefault("stealth_bonus")
            - stats.GetValueOrDefault("breaker_bonus") - stats.GetValueOrDefault("final_defense_bonus");
        int penalty = Round(Math.Max(0, baseline) * ParamFloat(card, "attack_reduction_per_stack", .05f));
        for (int i = 0; i < Param(card, "stacks", 3); ++i)
        {
            int reduction = Math.Min(unit.Attack, penalty);
            unit.Attack -= reduction;
            loss += reduction;
            stats[$"grudge_stack:{++unit.GrudgeStacks}"] = reduction;
        }
        stats["grudge_loss"] = loss;
        unit.GrudgeAttackPenaltyPerStack = penalty;
    }

    public static void TickGrudge(UnitState unit)
    {
        if (unit.GrudgeStacks <= 0) return;
        var stats = unit.RuntimeInts;
        var loss = stats.GetValueOrDefault("grudge_loss", unit.GrudgeStacks * unit.GrudgeAttackPenaltyPerStack);
        if (!stats.Remove($"grudge_stack:{unit.GrudgeStacks}", out var recovered)) recovered = unit.GrudgeAttackPenaltyPerStack;
        unit.Attack += recovered;
        if (--unit.GrudgeStacks == 0)
        {
            stats.Remove("grudge_loss");
            unit.GrudgeAttackPenaltyPerStack = 0;
        }
        else stats["grudge_loss"] = Math.Max(0, loss - recovered);
    }

    public void ResolveCardEffect(string handler)
    {
        var card = Context.Card.Definition;
        switch (handler) {
            case "STEAL_TEMPORARY": StealRandomOpponentCard(); break;
            case "STAR_UP": SetTargetStar(Param(card, "stars", 1)); break;
            case "HEAL_PERCENT":
                if (Context.Target != null) HealTarget(Round(Context.Target.MaxHp * ParamFloat(card, "max_hp_ratio", .15f)));
                break;
            case "CANCEL_NEXT_ACTIVE": Context.State.RuntimeFlags.Add($"cancel_active:{Context.OpponentDeck.OwnerId}"); break;
            case "DEAL_DAMAGE": DamageTarget(Param(card, "damage", 25)); break;
            case "DISCARD_DRAW_AP":
                if (!SelectBaseCards(Context, out var discards)) { Cancel(); break; }
                foreach (var held in discards) DiscardByEffect(Context, Context.OwnerDeck, held);
                Draw(Param(card, "draw", 2));
                if (Context.OwnerDeck.OwnerId == "player") Context.State.PlayerActionPoints += Param(card, "ap_gain", 2);
                else Context.State.EnemyActionPoints += Param(card, "ap_gain", 2);
                break;
            case "CONSUME_AP_REFUND_NEXT":
            case "CONSUME_AP_DRAW_REFUND": ResolveVariableCost(handler); break;
            case "APPLY_DAMAGE_ATTACK_BUFF":
                if (Context.Target is { Alive: true } ally && !ally.RuntimeInts.ContainsKey("shared_fate_bonus"))
                {
                    ally.DamageTakenMultiplier = 1f + ParamFloat(card, "damage_taken_increase", .2f);
                    int gain = Round(ally.Attack * ParamFloat(card, "attack_increase", .25f));
                    ally.RuntimeInts["shared_fate_bonus"] = gain;
                    ally.Attack += gain;
                }
                break;
            case "EXTRA_ATTACK_BUFF":
                if (Context.Target is { Alive: true } wielder)
                {
                    int gain = Round(wielder.Attack * ParamFloat(card, "attack_increase", .1f));
                    wielder.Attack += gain;
                    wielder.RuntimeInts["sword_bonus"] = wielder.RuntimeInts.GetValueOrDefault("sword_bonus") + gain;
                    wielder.ExtraAttacksRemaining += Param(card, "extra_attacks", 1);
                }
                break;
            case "SELECT_FROM_PILES":
                if (!SelectBaseCards(Context, out var available)) { Cancel(); break; }
                foreach (var selected in available)
                {
                    Context.OwnerDeck.DrawPile.Remove(selected);
                    Context.OwnerDeck.DiscardPile.Remove(selected);
                    selected.Zone = CardInstance.ZoneKind.Hand;
                    selected.FaceUp = Context.OwnerDeck.OwnerId == "player";
                    Context.OwnerDeck.Hand.Add(selected);
                }
                Context.Log(Context.OwnerDeck.OwnerId == "player"
                    ? $"侦查获得「{string.Join("」「", available.Select(item => item.Definition.display_name))}」"
                    : $"敌方通过侦查获得 {available.Count} 张锦囊");
                break;
            case "SILENCE":
                if (Context.Target is { Alive: true } silenced) silenced.CeasefireTurns = Math.Max(silenced.CeasefireTurns, Param(card, "rounds", 2) + 1);
                break;
            case "TRUE_DAMAGE":
                if (Context.Target is { Alive: true } victim) DealDamage(victim, Round(victim.MaxHp * ParamFloat(card, "max_hp_ratio", .35f)), "TRUE");
                break;
            case "ONGOING_SHIELD":
                foreach (var unit in FriendlyUnits.Where(unit => unit.Alive && unit.CountsForOutcome))
                    unit.ShieldPoints += Round(unit.MaxHp * ParamFloat(card, "shield_ratio", .05f));
                break;
            case "PREVENT_DISCARD": break;
            case "DRAW_ON_PLACE_AND_NEXT": Draw(Context.State.CurrentPassiveEvent?.EventKey == "NEXT_ALLY_TURN_STARTED" ? Param(card, "next_turn_draw", 1) : Param(card, "immediate_draw", 2)); break;
            case "REVIVE_WITH_PENALTY":
                if (Context.Target is { Alive: false, TriggersHeroDeath: true } fallen)
                {
                    fallen.Hp = Math.Max(1, Round(fallen.MaxHp * ParamFloat(card, "hp_ratio", .4f)));
                    fallen.LowerStarTo(fallen.Star - Param(card, "star_reduction", 1));
                    fallen.DeathHandled = false;
                }
                break;
            case "HARD_CHOICE":
                var otherHand = Context.OpponentDeck.Hand.Where(held => held != Context.State.CurrentPassiveEvent?.SubjectCard).ToList();
                if (Context.State.CurrentPassiveEvent?.DiscardForHardChoice != false && otherHand.Count > 0 && !Context.State.PreventsDiscard(Context.OpponentDeck.OwnerId))
                    DiscardByEffect(Context, Context.OpponentDeck, otherHand[Context.State.Random.Next(otherHand.Count)]);
                else
                {
                    var affected = OpposingUnits.Where(unit => unit.Alive && unit.CountsForOutcome).OrderBy(_ => Context.State.Random.Next()).FirstOrDefault();
                    if (affected != null)
                    {
                        var loss = Math.Max(0, Round(affected.Attack * ParamFloat(card, "attack_ratio", .1f)));
                        affected.Attack -= loss;
                        affected.RuntimeInts["coercion_attack_loss"] = affected.RuntimeInts.GetValueOrDefault("coercion_attack_loss") + loss;
                    }
                }
                break;
            case "INCREASE_NEXT_COST": Context.State.IncreaseNextActiveCost(Context.OpponentDeck.OwnerId, Param(card, "cost_increase", 1)); break;
            case "GAMBLE_AP": SetRandomActionPointsV2(); break;
            case "EMERGENCY_DRAW": RefillHand(Param(card, "draw", 5)); break;
            case "REDIRECT_ATTACK": RedirectToAdjacent(); break;
            case "COPY_AND_EXPIRE": CopyResolvedCard(); break;
            case "HEAL_CLEANSE": HealTarget(Param(card, "heal", 20)); break;
            case "RESTRICT_HERO_ACTIONS": Context.State.RestrictHeroActions(Context.OpponentDeck.OwnerId); break;
            case "CANCEL_PENDING_EFFECT": case "CANCEL_DAMAGE": case "CANCEL_DRAW": Cancel(); break;
            case "DAMAGE_STAR_ALL": DamageTarget(Param(card, "damage", 15)); break;
            case "APPLY_SHIELD": if (Context.Target is { Alive: true } armored) armored.ShieldPoints += Round(armored.MaxHp * ParamFloat(card, "max_hp_ratio", .2f)); break;
            case "LINK_RESONANCE": if (Context.Source != null && Context.Target != null) { Context.Source.LinkTurns = 1; Context.Target.LinkTurns = 1; } break;
            case "ZERO_HAND_COSTS": ZeroOtherHandCosts(); break;
            case "APPLY_DAMAGE_HEAL_AMPLIFY": if (Context.Target != null) Context.Target.DamageTakenMultiplier = 1.1f; break;
            case "FREE_UNANSWERED_ATTACK": DamageRandomEnemy(Context.Source?.Attack ?? Context.Target?.Attack ?? 0); break;
            case "PREPAY_AND_DISCARD": PrepayAllActionPointsAndDiscardOpponent(); break;
            case "APPLY_GRUDGE": foreach (var unit in OpposingUnits.Where(Eligible)) ApplyGrudge(unit, card); break;
            case "FORCE_MUTUAL_ATTACK": ForceOpponentsToAttack(); break;
            case "APPLY_CEASEFIRE": foreach (var unit in OpposingUnits.Where(unit => unit.Alive)) unit.CeasefireTurns = Param(card, "silence_turns", 2); break;
            case "RANDOM_CROSS_ATTACK": RandomCrossAttack(); break;
            case "TEMP_RANDOM_CLASS": TemporarilyRandomizeOpponentClass(); break;
            case "COUNTER_PASSIVE_SET": CounterPassiveSet(); break;
            case "REVIVE_REDUCED_MAX_HP": if (Context.Target != null && !Context.Target.Alive) { Context.Target.MaxHp = Math.Max(1, (int)Math.Floor(Context.Target.MaxHp * .8)); Context.Target.Hp = Context.Target.MaxHp; } break;
            case "TARGETED_HARD_CHOICE": DiscardOpponentHand(1); break;
            case "NEXT_ENEMY_CARD_COST_UP": foreach (var held in Context.OpponentDeck.Hand) held.RuntimeCostModifier += 1; break;
            case "REFILL_HAND": Draw(Math.Max(0, 5 - Context.OwnerDeck.Hand.Count)); break;
            case "REDIRECT_TO_ADJACENT": RedirectToAdjacent(); break;
            case "SWAP_CLASS_AND_ATTACK": TemporarilySwapOpposingStats(); break;
            case "DISCARD_EQUAL_DRAW": DiscardOtherHand(); break;
            case "GAMBLE_ACTION_POINTS": SetRandomActionPoints(); break;
            case "COPY_RESOLVED_CARD": CopyResolvedCard(); break;
            case "SUMMON_DELAYED_RABBIT": SummonDelayedRabbit(); break;
            default: if (!ExpansionActiveEffects.Resolve(Context, handler) && !ExpansionPassiveEffects.Resolve(Context, handler)) throw new InvalidOperationException($"未注册的卡牌处理器：{handler}"); break;
        }
    }

    private void ResolveVariableCost(string handler)
    {
        var state = Context.State;
        var card = Context.Card.Definition;
        bool player = Context.OwnerDeck.OwnerId == "player";
        int x = player ? state.PlayerActionPoints : state.EnemyActionPoints;
        bool free = Context.Card.RuntimeCostOverride == 0;
        if (x < Param(card, "minimum_x", 1) && !free) { Cancel(); return; }
        if (!free)
        {
            if (player) state.PlayerActionPoints = 0;
            else state.EnemyActionPoints = 0;
        }
        if (handler == "CONSUME_AP_REFUND_NEXT")
        {
            int next = x + Param(card, "next_turn_set_offset", 1);
            if (player) state.PlayerNextTurnActionPointsOverride = next;
            else state.EnemyNextTurnActionPointsOverride = next;
            return;
        }
        Draw(x + Param(card, "draw_offset", -1));
        int gain = x + Param(card, "current_ap_gain_offset", 3);
        int delta = Param(card, "next_turn_ap_delta", -2);
        if (player) { state.PlayerActionPoints += gain; state.PlayerNextTurnBonus += delta; }
        else { state.EnemyActionPoints += gain; state.EnemyNextTurnBonus += delta; }
    }

    private void SetRandomActionPointsV2()
    {
        var player = Context.OwnerDeck.OwnerId == "player";
        if (Context.State.Random.NextDouble() < ParamFloat(Context.Card.Definition, "success_chance", .5f))
        {
            var maximum = Context.State.CurrentPassiveEvent?.MaximumActionPoints ?? BattleState.DefaultActionPoints;
            if (player) Context.State.PlayerActionPoints = maximum; else Context.State.EnemyActionPoints = maximum;
        }
        else if (player) Context.State.PlayerNextTurnBonus -= 3; else Context.State.EnemyNextTurnBonus -= 3;
    }

    private static bool HasExposeConsequences(CardDefinition exposedPassive) =>
        Param(exposedPassive, "expose_ap_bonus", 0) > 0
        || (exposedPassive.effect_params.TryGetValue("expose_penalty_ratio", out Godot.Variant ratio) && ratio.VariantType == Godot.Variant.Type.Float)
        || exposedPassive.handler_key == "TARGETED_HARD_CHOICE";

    private void ApplyExposePenalty(CardDefinition exposedPassive, string exposedOwnerId)
    {
        if (!HasExposeConsequences(exposedPassive)) return;
        var deck = exposedOwnerId == "player" ? Context.State.PlayerDeck : Context.State.EnemyDeck;
        if (Param(exposedPassive, "expose_ap_bonus", 0) > 0)
        {
            if (exposedOwnerId == "player") Context.State.PlayerNextTurnBonus += Param(exposedPassive, "expose_ap_bonus", 0);
            else Context.State.EnemyNextTurnBonus += Param(exposedPassive, "expose_ap_bonus", 0);
        }
        if (exposedPassive.effect_params.TryGetValue("expose_penalty_ratio", out Godot.Variant ratioValue) && ratioValue.VariantType == Godot.Variant.Type.Float)
        {
            var units = exposedOwnerId == "player" ? Context.State.PlayerUnits : Context.State.EnemyUnits;
            foreach (var unit in units.Where(unit => unit.Alive)) unit.MaxHp = Math.Max(1, (int)Math.Floor(unit.MaxHp * (1f - ratioValue.AsSingle())));
        }
        if (exposedPassive.handler_key == "TARGETED_HARD_CHOICE" && deck.Hand.Count > 0)
            deck.Discard(deck.Hand[Context.State.Random.Next(deck.Hand.Count)]);
    }

    public void ForceOpponentsToAttack()
    {
        var units = OpposingUnits.Where(unit => unit.Alive).OrderBy(_ => Context.State.Random.Next()).Take(2).ToList(); if (units.Count < 2) return;
        var firstAttack = units[0].Attack; var secondAttack = units[1].Attack; units[0].Hp = Math.Max(0, units[0].Hp - secondAttack); units[1].Hp = Math.Max(0, units[1].Hp - firstAttack);
    }
    private static int Param(CardDefinition card, string key, int fallback) => card.effect_params.TryGetValue(key, out Godot.Variant value) && value.VariantType == Godot.Variant.Type.Int ? value.AsInt32() : fallback;
}
