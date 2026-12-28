using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Run the shipped Lua entries, including the handlers whose successful result cancels an event.
public static class PassiveP0Regression
{
    public static void Run()
    {
        using var resolver = new CardResolver();
        var cards = CardCatalog.Load().ToDictionary(c => c.design_code);
        var tested = new HashSet<string>();
        CardInstance Card(int number, string owner = "player") => new(cards[$"TP-{number:000}"], owner);
        CardInstance Active(string owner = "ai") => new(cards["TA-001"], owner);
        var own = new DeckState();
        var opponent = new DeckState();
        var state = new BattleState(own, opponent);
        var ally = Hero();
        var foe = Hero();

        void Reset()
        {
            own.Setup([], "player"); opponent.Setup([], "ai");
            state = new BattleState(own, opponent, 31);
            ally = Hero(); foe = Hero();
            state.PlayerUnits.Add(ally); state.EnemyUnits.Add(foe);
            state.SetSlotUnit("player", 0, ally); state.SetSlotUnit("ai", 0, foe);
        }
        CardInstance Set(int number, int slot, string owner = "player")
        {
            var deck = owner == "player" ? own : opponent;
            var card = Card(number, owner);
            deck.Hand.Add(card);
            Check(state.TryPlacePassive(owner, slot, card) && deck.SetPassive(card), $"无法设置 {card.Definition.design_code}");
            return card;
        }
        bool Eligible(CardInstance card, PassiveEventContext evt) =>
            PassiveTriggerResolver.CanTrigger(state.Passives.Single(p => p.Card == card), evt, state);
        CardExecutionContext Context(CardInstance card, PassiveEventContext? evt = null,
            Func<DamageRequest, int, DamageResult>? damage = null) => new()
        {
            State = state, Card = card, Source = evt?.SourceUnit, Target = evt?.SubjectUnit,
            OwnerDeck = card.OwnerId == "player" ? own : opponent,
            OpponentDeck = card.OwnerId == "player" ? opponent : own, Log = _ => { }, DamageHandler = damage
        };
        CardExecutionContext Fire(CardInstance card, PassiveEventContext evt, Func<DamageRequest, int, DamageResult>? damage = null)
        {
            var exec = Context(card, evt, damage);
            var previous = state.CurrentPassiveEvent;
            state.CurrentPassiveEvent = evt;
            try
            {
                var ok = resolver.Resolve(exec, out var error);
                Check(ok || exec.Cancelled && error == "CANCELLED", $"{card.Definition.design_code} Lua 结算失败 {error}");
                tested.Add(card.Definition.design_code);
                return exec;
            }
            finally { state.CurrentPassiveEvent = previous; }
        }
        PassiveEventContext Hit(int damage) => new() { EventKey = "BEFORE_DAMAGE", AttackTarget = ally, SubjectUnit = ally, SourceUnit = foe, PendingDamage = damage };
        PassiveEventContext Placed(CardInstance card) => new() { EventKey = "PASSIVE_SET", SubjectCard = card, SubjectOwnerId = card.OwnerId };
        var start = new PassiveEventContext { EventKey = "ALLY_TURN_STARTED", SubjectOwnerId = "player" };
        var end = new PassiveEventContext { EventKey = "ALLY_TURN_ENDED", SubjectOwnerId = "player" };
        var next = new PassiveEventContext { EventKey = "NEXT_ALLY_TURN_STARTED", SubjectOwnerId = "player" };
        var draw = new PassiveEventContext { EventKey = "BEFORE_DRAW", SubjectOwnerId = "ai" };
        var phase = new PassiveEventContext { EventKey = "ENEMY_BATTLE_PHASE_STARTED", SubjectOwnerId = "ai" };

        Reset();
        var blocked = Card(1);
        own.Hand.Add(blocked);
        blocked.CooldownRemaining = 1;
        Check(!state.TryPlacePassive("player", 1, blocked) && state.Passives.Count == 0, "冷却中的牌不可设置");
        blocked.CooldownRemaining = 0;
        Check(state.TryPlacePassive("player", 1, blocked) && !state.TryPlacePassive("player", 0, blocked)
            && own.SetPassive(blocked), "一个实例不能占两格");
        var first = Set(1, 0);
        var collected = new PassiveTriggerResolver().Collect(state, "player", "BEFORE_DAMAGE", Hit(5));
        Check(collected.Single().Card == first && Fire(first, Hit(5)).Cancelled && state.Passives.Single().Card == blocked,
            "TP-001 同一伤害只能消耗一张异议，并按战门格号结算");
        var substitute = Set(25, 2);
        var duplicate = Card(25);
        own.Hand.Add(duplicate);
        Check(!state.TryPlacePassive("player", 0, duplicate), "TP-025 每方一次，不能重复盖放");
        ally.Hp = 12; ally.MaxHp = 70; ally.ShieldPoints = 6; ally.DamageTakenMultiplier = 1.2f;
        var minor = Hit(DamageResolution.PreviewHpDamage(ally, 15));
        Check(minor.PendingDamage == 11 && !Eligible(substitute, minor) && !Fire(substitute, minor).Cancelled
            && ally.ShieldPoints == 6, "TP-025 护盾吸收后未致命，不耗牌也不加盾");
        foreach (var tag in new[] { "TRUE", "LIFE_COST" })
        {
            var bypass = new PassiveEventContext { EventKey = "BEFORE_DAMAGE", AttackTarget = ally, PendingDamage = 99, DamageTag = tag };
            Check(!Eligible(substitute, bypass) && !Fire(substitute, bypass).Cancelled, $"TP-025 不得响应 {tag}");
        }
        var lethal = Hit(DamageResolution.PreviewHpDamage(ally, 16));
        Check(lethal.PendingDamage == 12 && Eligible(substitute, lethal) && Fire(substitute, lethal).Cancelled
            && ally.Hp == 12 && ally.ShieldPoints == 24 && !Eligible(substitute, lethal)
            && !Fire(substitute, lethal).Cancelled && ally.ShieldPoints == 24,
            "TP-025 恰好致命也应阻止，原盾保留并叠加 70 × 25% 四舍五入所得 18 盾，单方每局一次");
        ally.DamageTakenMultiplier = 1f;
        ally.ShieldPoints = 0;
        ally.MaxHp = ally.Hp = 100;
        state.RemovePassive(substitute);
        Check(!state.TryPlacePassive("player", 0, duplicate) && own.Hand.Contains(duplicate), "TP-025 已发动后不能再次付费设伏");
        own.Hand.Remove(duplicate);
        var enemySubstitute = Set(25, 0, "ai");
        var incoming = new PassiveEventContext { EventKey = "BEFORE_DAMAGE", SubjectUnit = foe, SourceUnit = ally, PendingDamage = 110 };
        Check(Eligible(enemySubstitute, incoming) && Fire(enemySubstitute, incoming).Cancelled && foe.ShieldPoints == 25 && !Eligible(enemySubstitute, incoming),
            "TP-025 我方消耗替身次数不能影响对方");
        ally.CountsForOutcome = false;
        Check(!Eligible(blocked, Hit(1)), "非英雄召唤物不能消耗英雄专属挡伤");
        ally.CountsForOutcome = true;
        var mutual = Card(24);
        ally.Hp = 23; foe.ShieldPoints = 3;
        Check(!Fire(mutual, Hit(22)).Cancelled && Fire(mutual, Hit(90)).Cancelled && foe.Hp == 80 && foe.ShieldPoints == 0,
            "TP-024 仅致命时返还实际可损失的生命，并经过对方护盾");
        Check(!Fire(mutual, new() { EventKey = "BEFORE_DAMAGE", AttackTarget = ally, PendingDamage = 99, SuppressRecursiveResponses = true }).Cancelled,
            "TP-024 不得递归响应反制伤害");
        DamageResult NoWindow(DamageRequest request, int amount) =>
            throw new InvalidOperationException("复制、反制伤害不得重复打开响应窗口");
        foe.DamageTakenMultiplier = 1.2f;
        foe.ShieldPoints = 3;
        Check(Fire(mutual, Hit(90), NoWindow).Cancelled && foe.Hp == 56 && foe.ShieldPoints == 0,
            "TP-024 返回的普通伤害应先扣盾再计算易伤，且不再触发其他反制");

        Reset();
        var shield = Set(2, 0);
        ally.MaxHp = 50;
        Fire(shield, new() { EventKey = "ON_PLACED", SubjectCard = shield }); Fire(shield, start);
        Check(ally.ShieldPoints == 6 && PassiveTriggerResolver.StaysInGate(shield), "TP-002 半点向上取整，护盾可叠加");
        var prevent = Set(11, 1);
        Fire(prevent, new() { EventKey = "ON_PLACED", SubjectCard = prevent });
        Check(state.PreventsDiscard("player") && !state.PreventsDiscard("ai"), "TP-011 仅保护己方");
        var retained = Active("player");
        own.Hand.Add(retained);
        var net = Card(30, "ai");
        Check(Fire(net, new() { EventKey = "BEFORE_ATTACK", SourceUnit = ally }).Cancelled && own.Hand.Contains(retained),
            "TP-030 拦截攻击时不能弃掉神器2保护的手牌");
        state.RemovePassive(prevent);
        PassiveTriggerResolver.FinishLeaving(own, prevent, false);
        Check(prevent.CooldownRemaining == 2 && !state.PreventsDiscard("player"), "TP-011 离场后应冷却并停止保护");
        Fire(net, new() { EventKey = "BEFORE_ATTACK", SourceUnit = ally });
        Check(own.DiscardPile.Contains(retained) && !Fire(net, new() { EventKey = "BEFORE_ATTACK", SourceUnit = ally }).Cancelled,
            "TP-030 空手时攻击照常进行");
        var book = Set(12, 2);
        own.DrawPile.AddRange(Enumerable.Range(0, 4).Select(_ => Active("player")));
        Fire(book, new() { EventKey = "ON_PLACED", SubjectCard = book });
        Check(own.Hand.Count == 2 && PassiveTriggerResolver.StaysInGate(book, "ON_PLACED"), "TP-012 放置时抽二并留场");
        Fire(book, next);
        state.RemovePassive(book);
        PassiveTriggerResolver.FinishLeaving(own, book);
        Check(own.Hand.Count == 3 && book.CooldownRemaining == 2 && own.DiscardPile.Contains(book), "TP-012 下回合再抽一并冷却");
        state.RemovePassive(shield);
        PassiveTriggerResolver.FinishLeaving(own, shield, resolved: false);
        own.TickCooldowns();
        Check(shield.CanPlay && prevent.CooldownRemaining == 1 && book.CooldownRemaining == 1, "神器离场冷却 1/2/2 回合");
        own.TickCooldowns();
        Check(prevent.CanPlay && book.CanPlay, "神器2和神器3第二次冷却计时后应可使用");

        Reset();
        var oldExpose = Set(3, 2);
        var newExpose = Set(3, 0);
        var fuse = Set(17, 1, "ai");
        Check(state.MatchingPassives("player", "PASSIVE_SET").Single().Card == oldExpose, "TP-003 优先最早设置的揭穿");
        Fire(oldExpose, Placed(fuse));
        Check(!Eligible(newExpose, Placed(fuse)) && state.InvalidatedPassives.Single().Card == fuse, "TP-003 不得重复揭穿");
        ExpansionPassiveEffects.OnInvalidated(Context(fuse));
        Check(foe.Hp == 85 && ally.Hp == 100, "TP-017 揭穿引信反噬持有者");
        var trap = Set(17, 1);
        Fire(trap, end); Fire(trap, end);
        Check(!Eligible(trap, end) && trap.RuntimeInts["latent"] == 1 && foe.Hp == 85, "TP-017 同回合不能重复扣减");
        state.AdvanceTurn(); Fire(trap, end);
        Check(foe.Hp == 70 && state.Passives.All(p => p.Card != trap), "TP-017 第二个自身回合结束时离场");

        Reset();
        var armored = new UnitState { Definition = new HeroDefinition { id = "hero_role_1" },
            Hp = 70, MaxHp = 100, ShieldPoints = 3, DamageTakenMultiplier = 1.2f };
        state.EnemyUnits.Clear();
        state.EnemyUnits.Add(armored);
        state.SetSlotUnit("ai", 0, armored);
        int windows = 0;
        DamageResult OpenWindow(DamageRequest request, int amount)
        {
            Check(request.Tag == "NORMAL" && !request.SuppressRecursiveResponses, "引信与毒雾首次伤害均可响应");
            windows++;
            return DamageResolution.Apply(request, amount, cancelled: windows == 2);
        }
        var timed = Set(17, 0);
        Fire(timed, end, OpenWindow);
        state.AdvanceTurn();
        Fire(timed, end, OpenWindow);
        Check(windows == 1 && armored.Hp == 59 && armored.ShieldPoints == 0,
            "TP-017 15 点普通伤害仅减伤一次，护甲后 12、扣盾后 9、易伤后 11");
        ally.DamageTakenMultiplier = 1.2f;
        ExpansionPassiveEffects.OnInvalidated(Context(Card(17)));
        Check(ally.Hp == 82, "TP-017 引信遭揭穿的己方伤害也受易伤影响");
        var toxic = Set(22, 0);
        Fire(toxic, start, OpenWindow);
        Check(windows == 2 && armored.Hp == 59 && toxic.RuntimeInts["corrosion_count"] == 1,
            "TP-022 首次伤害能被抵消，并消耗本次侵蚀计数");
        state.AdvanceTurn();
        Fire(toxic, start, OpenWindow);
        Check(windows == 3 && armored.Hp == 55, "TP-022 第二次侵蚀 5 点，护甲后 3，易伤后 4");
        ExpansionPassiveEffects.CopyEffect(Context(Card(18, "ai"), damage: NoWindow), toxic);
        Check(ally.Hp == 76 && toxic.RuntimeInts["corrosion_count"] == 2,
            "TP-018 镜像毒雾仅复制本次 5 点普通伤害，不更新原牌计数或再次触发响应");

        Reset();
        var dying = Set(20, 2);
        var cost = Set(2, 1);
        var blood = Set(19, 0);
        ally.Hp = 0; ally.Star = 3; ally.HasAttackedThisTurn = true;
        var death = new PassiveEventContext { EventKey = "HERO_DIED", SubjectUnit = ally, SubjectOwnerId = "player", SacrificeCard = dying };
        Fire(blood, death);
        Check(ally.Hp == 50 && ally.Star == 3 && !ally.HasAttackedThisTurn && own.DiscardPile.Single() == dying
            && state.Passives.Any(p => p.Card == cost), "TP-019 必须献祭指定牌，不能触发己方遗言");
        Fire(Card(20), new() { EventKey = "REMOVED_FROM_GATE", RemovedByOwnerId = "ai" });
        Check(ally.Hp == 65, "TP-020 敌方移除才触发治疗");
        ally.Hp = 0;
        var revival = Card(4);
        Fire(revival, death); PassiveTriggerResolver.FinishLeaving(own, revival);
        Check(ally.Hp == 40 && ally.Star == 2 && own.ExilePile.Single() == revival && !Eligible(blood, death), "TP-004 复活后放逐，不再消耗血祭");
        var final = Set(28, 2);
        var fallen = Hero(); fallen.Hp = 0;
        state.PlayerUnits.Add(fallen);
        state.PlayerUnits.Add(new UnitState { Hp = 30, CountsForOutcome = false, TriggersHeroDeath = false });
        var loss = new PassiveEventContext { EventKey = "HERO_DIED", SubjectUnit = fallen, SubjectOwnerId = "player" };
        Check(state.MatchingPassives("player", "HERO_DIED").Last().Card == final && Eligible(final, loss), "TP-028 复活后判定且兔子不计英雄");
        Fire(final, loss); state.RemovePassive(final); PassiveTriggerResolver.FinishLeaving(own, final);
        Check(ally.Hp == 100 && ally.Attack == 30 && ally.RuntimeFlags.Contains("retaliation_immune") && own.ExilePile.Contains(final), "TP-028 触发后放逐");

        Reset();
        var twinned = Set(18, 0);
        var fog = Set(22, 1, "ai");
        Fire(twinned, Placed(fog));
        var turret = Set(21, 0, "ai");
        Fire(twinned, Placed(turret));
        Check(twinned.RuntimeStrings["mirror_instance"] == fog.InstanceId, "TP-018 已有记录不得覆盖");
        var enemyStart = new PassiveEventContext { EventKey = "ALLY_TURN_STARTED", SubjectOwnerId = "ai" };
        Fire(fog, enemyStart);
        Check(ally.Hp == 97 && !Eligible(fog, enemyStart), "TP-022 每个己方回合最多一次");
        state.RemovePassive(fog);
        Check(state.RestorePassive("ai", 1, fog) && fog.RuntimeInts["corrosion_count"] == 1, "存档恢复不能重置毒雾");
        state.AdvanceTurn(); Fire(fog, enemyStart);
        ExpansionPassiveEffects.CopyEffect(Context(twinned), fog);
        Check(ally.Hp == 92 && foe.Hp == 95 && fog.RuntimeInts["corrosion_count"] == 2 && !twinned.RuntimeInts.ContainsKey("corrosion_count"),
            "TP-018 镜像只复制当前原子效果，不复制持续计数");
        state.AdvanceTurn(); Fire(fog, enemyStart);
        Check(ally.Hp == 85 && state.Passives.All(p => p.Card != fog), "TP-022 第三次结算后必须离场");
        opponent.Hand.Add(fog);
        Check(state.TryPlacePassive("ai", 1, fog) && !fog.RuntimeInts.ContainsKey("corrosion_count"), "再次设置应重置毒雾");

        Reset();
        var mirror = Set(18, 1, "ai");
        var sacrifice = Set(21, 0);
        var altar = Set(19, 1);
        Fire(mirror, Placed(sacrifice));
        ally.Hp = 0;
        Fire(altar, new() { EventKey = "HERO_DIED", SubjectUnit = ally, SubjectOwnerId = "player", SacrificeCard = sacrifice });
        Check(own.DiscardPile.Single() == sacrifice && opponent.DiscardPile.Single() == mirror
            && !mirror.RuntimeStrings.ContainsKey("mirror_instance") && ally.Hp == 50 && foe.Hp == 100,
            "TP-018/019 被记录的炮台提前被献祭时镜像失效，不发动伤害");

        Reset();
        var cannon = Set(21, 2);
        var chain = Set(16, 1);
        Set(22, 0);
        Fire(chain, new() { EventKey = "AFTER_CARD_RESOLVE", SubjectCard = Active(), SubjectOwnerId = "ai" });
        var shot = Fire(cannon, phase);
        Check(PassiveTriggerResolver.ResolveChain(shot) && !PassiveTriggerResolver.ResolveChain(shot)
            && foe.Hp == 50 && state.PlayerNextTurnBonus == -2, "TP-016/021 强化最早设置的牌，不能重复支付过载代价");
        var storm = Card(6);
        Fire(storm, end); Fire(storm, end);
        state.AdvanceTurn();
        Check(state.NextActiveCostIncrease("ai") == 2 && state.NextActiveCostIncrease("player") == 0, "TP-006 加费应叠加并跨回合保留");
        state.ConsumeNextActiveCostIncrease("ai");
        Check(state.NextActiveCostIncrease("ai") == 0, "TP-006 下一张主动结算后加费应消失");
        Fire(Card(29), new() { EventKey = "ENEMY_TURN_STARTED", SubjectOwnerId = "ai" });
        Check(state.EnemyActionPoints == 4 && state.PlayerNextTurnBonus == -1, "TP-029 虹吸叠加已有的过载");
        var success = false; var penalty = false;
        for (var seed = 1; seed <= 20; seed++)
        {
            state.ResetRandom(seed);
            state.PlayerActionPoints = state.PlayerNextTurnBonus = 0;
            Fire(Card(13), new() { EventKey = "ACTION_POINTS_ZERO", SubjectOwnerId = "player", MaximumActionPoints = 8 });
            success |= state.PlayerActionPoints == 8 && state.PlayerNextTurnBonus == 0;
            penalty |= state.PlayerActionPoints == 0 && state.PlayerNextTurnBonus == -3;
        }
        Check(success && penalty, "TP-013 赌需覆盖动态 AP 上限与下回合 -3 两个分支");

        Reset();
        var played = Active();
        opponent.Hand.Add(played); foe.Attack = 25;
        Fire(Card(5), new() { EventKey = "CARD_TARGETED", SubjectCard = played, SubjectUnit = ally });
        Check(foe.Attack == 22 && opponent.Hand.Single() == played, "TP-005 排除正在打出的牌，按 10% 四舍五入削减攻击");
        var backstab = Set(9, 0);
        Check(!Eligible(backstab, new() { EventKey = "BEFORE_ATTACK", AttackTargetSlot = 0, AliveAllySlots = [0] }), "TP-009 无替代目标不能消耗");
        var attack = new PassiveEventContext { EventKey = "BEFORE_ATTACK", AttackTargetSlot = 0, AliveAllySlots = [0, 4], SourceUnit = foe };
        Fire(backstab, attack);
        Check(attack.RedirectSlot == 4, "TP-009 非相邻存活目标也可改向");
        foe.ShieldPoints = 100; foe.Attack = 21;
        Check(!Fire(Card(23), attack).Cancelled && foe.Hp == 89 && foe.ShieldPoints == 100, "TP-023 契约费用绕过护盾并向上取整");
        foe.Hp = 11;
        Check(Fire(Card(23), attack).Cancelled && foe.Hp == 11, "TP-023 不能支付致死费用");
        Check(Fire(Card(8), draw).Cancelled, "TP-008 应取消抽牌");
        var cage = Set(10, 1);
        var spareCage = Set(10, 2);
        Check(Eligible(cage, phase) && !Fire(cage, phase).Cancelled && state.HeroActionsRestricted("ai")
            && !state.HeroActionsRestricted("player") && !Eligible(spareCage, phase),
            "TP-010 仅限制敌方英雄行动，不跳过战斗阶段或连耗第二张囚笼");
        state.RemovePassive(cage);
        PassiveTriggerResolver.FinishLeaving(own, cage);
        state.EndBattlePhase("ai");
        Check(own.DiscardPile.Contains(cage) && Eligible(spareCage, phase), "TP-010 应弃置并在阶段结束解除限制");
        var slot = new PassiveEventContext { EventKey = "ENEMY_SLOT_EMPTY", SubjectOwnerId = "ai", SubjectSlotIndex = 1 };
        var rabbit = Set(15, 1);
        Fire(rabbit, slot);
        Check(state.PendingSummons.Single().SlotIndex == 1 && !Eligible(rabbit, slot), "TP-015 同一空槽不能接收两只兔子");

        Reset();
        var active = Active();
        var copyCard = Set(14, 0);
        Fire(copyCard, new() { EventKey = "AFTER_CARD_RESOLVE", SubjectCard = active });
        var copy = own.Hand.Single();
        Check(copy.Zone == CardInstance.ZoneKind.Hand && copy.IsTemporaryCopy && !Eligible(copyCard,
            new() { EventKey = "AFTER_CARD_RESOLVE", SubjectCard = copy }), "TP-014 临时复制不得被再次复制");
        state.AdvanceTurn();
        Check(own.Hand.Contains(copy), "对手回合得到的复制牌应保留至己方行动");
        own.DiscardRemainingHand(true);
        Check(own.ExilePile.Single() == copy, "复制牌到己方回合结束必须放逐");
        var legacy = new CardInstance(active.Definition, "player", "ai") { ReturnToOriginalOwnerDiscardAtTurnEnd = true };
        own.Hand.Add(legacy); state.AdvanceTurn();
        Check(opponent.DiscardPile.Single() == legacy && legacy.OwnerId == "ai", "旧存档临时借牌应归还原牌堆");
        Fire(Card(27), draw);
        Check(opponent.PeekPreparedTop() == legacy && own.Hand.Single().IsTemporaryCopy, "TP-027 回洗后看顶牌，原牌不移动");
        own.Hand.Clear();
        var pickup = Active("player"); own.DiscardPile.Add(pickup);
        Fire(Card(26), next);
        Check(own.Hand.Single() == pickup && pickup.Zone == CardInstance.ZoneKind.Hand, "TP-026 未取回弃牌堆顶");
        own.Hand.Clear();
        own.DrawPile.AddRange(Enumerable.Range(0, 6).Select(_ => Active("player")));
        Fire(Card(7), new() { EventKey = "HAND_EMPTY" });
        Check(own.Hand.Count == 5, "TP-007 未补足五张手牌");
        Reset();
        own.Hand.AddRange(Enumerable.Range(0, DeckState.HandLimit).Select(_ => Active("player")));
        var heldTop = Active("player");
        own.DiscardPlaced(heldTop);
        Fire(Card(26), next);
        var nextEnemy = Active();
        opponent.DrawPile.Add(nextEnemy);
        Fire(Card(27), draw);
        Check(own.Hand.Count == DeckState.HandLimit && own.DiscardPile.Single() == heldTop
            && own.ExilePile.Single() is { IsTemporaryCopy: true, RuntimeCostOverride: 0 }
            && opponent.PeekPreparedTop() == nextEnemy, "TP-026/027 手牌已满时保留弃牌堆顶，复制直接放逐并保留原牌");
        Check(tested.Count == 30, $"被动规则回归仅执行 {tested.Count}/30 个 Lua 入口");
        GD.Print("[PASS] PassiveP0Regression：30 张伏牌 Lua 入口及触发、消费、镜像和回合边界通过");
    }

    private static UnitState Hero() => new() { Hp = 100, MaxHp = 100, Attack = 20, Definition = new HeroDefinition { id = "passive_test" } };
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
