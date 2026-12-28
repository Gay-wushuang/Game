using System;
using System.Collections.Generic;
using System.Linq;

public static class ExpansionActiveEffects
{
    public static readonly HashSet<string> Handlers = new(StringComparer.Ordinal) {
        "DESPERATE_GAMBIT", "CHAIN_SCHEME", "GATHERING_FORCE", "GRAFT_BUFF", "BURN_BOOKS",
        "CICADA_ESCAPE", "FLAME_MARK", "MEND_BROKEN_MIRROR", "HEAVENLY_REINFORCEMENT",
        "BACKLASH_CURSE", "STEAL_DAYLIGHT", "RECUPERATE", "COVERT_PASSAGE", "BREAKER", "UNDERMINE"
    };

    private static List<UnitState> Friendly(CardExecutionContext c) =>
        c.OwnerDeck.OwnerId == "player" ? c.State.PlayerUnits : c.State.EnemyUnits;

    private static List<UnitState> Opposing(CardExecutionContext c) =>
        c.OwnerDeck.OwnerId == "player" ? c.State.EnemyUnits : c.State.PlayerUnits;

    internal static string ValidationError(CardExecutionContext c)
    {
        string handler = c.Card.Definition.handler_key;
        if (!Handlers.Contains(handler)) return "";
        if (c.Source is not { Alive: true } source || !CardApi.Eligible(source) || !Friendly(c).Contains(source))
            return "请指定一名存活的我方英雄作为使用者";
        if (handler is "DESPERATE_GAMBIT" or "GRAFT_BUFF" or "FLAME_MARK" &&
            (!CardApi.Eligible(c.Target) || !Opposing(c).Contains(c.Target!))) return "请指定一名存活的敌方英雄";
        return handler switch
        {
            "DESPERATE_GAMBIT" when source.Hp <= 1 => "使用者生命不足",
            "GRAFT_BUFF" when !SelectBuffs(c, out _) => "敌方目标没有所选的可转移正面状态",
            "BURN_BOOKS" when !SelectBooks(c, out _, out _) => "请为每张不同的弃牌指定一名存活的敌方英雄",
            "MEND_BROKEN_MIRROR" when !Friendly(c).Concat(Opposing(c)).Any(Linked) => "当前场上没有绑定状态",
            "HEAVENLY_REINFORCEMENT" when c.DeployReserveHero == null => "目前不能部署后备英雄",
            "STEAL_DAYLIGHT" when !SelectCopies(c, out _) => "请从敌方弃牌堆顶三张牌中选择",
            "UNDERMINE" when c.OpponentDeck.Hand.Count == 0 && c.Selection != null => "所选敌方手牌已失效，请重新出牌",
            "UNDERMINE" when c.OpponentDeck.Hand.Count == 0 && c.State.PendingUndermine(c.OpponentDeck.OwnerId) > 0
                => "敌方已有待结算的釜底抽薪，不能重复预埋",
            "UNDERMINE" when c.OpponentDeck.Hand.Count > 0 && !SelectDiscards(c, out _) => "请选择有效的敌方手牌",
            "BREAKER" when Friendly(c).Count(CardApi.Eligible) >= Opposing(c).Count(CardApi.Eligible)
                => "破局者仅可在己方存活英雄较少时使用",
            _ => ""
        };
    }

    public static bool Resolve(CardExecutionContext c, string handler)
    {
        if (!Handlers.Contains(handler)) return false;
        if (ValidationError(c).Length > 0) { c.Cancelled = true; return true; }
        var source = c.Source!;
        int star = source.Star;
        var api = new CardApi(c);
        switch (handler)
        {
            case "DESPERATE_GAMBIT":
                int cost = CardApi.Round(source.Hp * (star >= 3 ? .30f : .20f));
                var paid = c.ApplyDamage(new(source, source, c.Card, cost, "LIFE_COST", BypassShield: true, IsLifeCost: true), cost);
                api.DealDamage(c.Target, CardApi.Round(paid.FinalHpDamage * (star >= 3 ? 2.5f : 2f)));
                break;
            case "CHAIN_SCHEME":
                c.State.RuntimeInts[$"chain:{c.OwnerDeck.OwnerId}"] = star >= 4 ? 2 : 1;
                c.State.RuntimeInts[$"chain_keep:{c.OwnerDeck.OwnerId}"] = star >= 3 ? 1 : 0;
                break;
            case "GATHERING_FORCE":
                int stacks = star >= 3 ? 3 : 2;
                if (!source.RuntimeInts.ContainsKey("charge_stacks"))
                {
                    int gain = CardApi.Round(source.Attack * .2f);
                    source.RuntimeInts["charge_bonus"] = gain;
                    source.Attack += gain;
                }
                source.RuntimeInts["charge_stacks"] = Math.Max(stacks, source.RuntimeInts.GetValueOrDefault("charge_stacks"));
                break;
            case "GRAFT_BUFF":
                SelectBuffs(c, out var buffs);
                var recipient = BuffRecipient(c);
                foreach (var key in buffs) TransferBuff(c.Target!, recipient, key);
                break;
            case "BURN_BOOKS":
                SelectBooks(c, out var books, out var victims);
                // 锁定所有目标后再支付代价。同一目标被前一段击破时，后续段不会改打其他英雄。
                foreach (var book in books) c.OwnerDeck.Exile(book);
                foreach (var victim in victims) api.DealDamage(victim, star >= 3 ? 8 : 5);
                break;
            case "CICADA_ESCAPE":
                source.RuntimeInts["cicada_rounds"] = star >= 5 ? -1 : 2;
                source.RuntimeInts["cicada_heal_pct"] = star >= 4 ? 30 : 15;
                break;
            case "FLAME_MARK":
                IEnumerable<UnitState> marked = star >= 3 ? Opposing(c).Where(CardApi.Eligible) : [c.Target!];
                foreach (var unit in marked)
                    unit.RuntimeInts["flame_marks"] = Math.Min(5, unit.RuntimeInts.GetValueOrDefault("flame_marks") + 3);
                break;
            case "MEND_BROKEN_MIRROR":
                BreakLinks(c, api);
                break;
            case "HEAVENLY_REINFORCEMENT":
                if (c.DeployReserveHero?.Invoke(star) != true) c.Cancelled = true;
                break;
            case "BACKLASH_CURSE":
                var enemies = Opposing(c).Where(CardApi.Eligible).ToArray();
                var allies = Friendly(c).Where(CardApi.Eligible).ToArray();
                foreach (var unit in enemies) api.DealDamage(unit, 15);
                if (star < 4) foreach (var unit in allies) api.DealDamage(unit, star >= 3 ? 4 : 8);
                break;
            case "STEAL_DAYLIGHT":
                SelectCopies(c, out var originals);
                foreach (var original in originals) CardApi.AddTemporaryCopy(c, original);
                break;
            case "RECUPERATE":
                foreach (var unit in Friendly(c).Where(CardApi.Eligible))
                {
                    unit.Hp = Math.Min(unit.MaxHp, unit.Hp + CardApi.Round(unit.MaxHp * (star >= 3 ? .15f : .10f)));
                    if (star < 4) unit.RuntimeFlags.Add("rest_no_attack");
                    else unit.RuntimeFlags.Remove("rest_no_attack");
                }
                break;
            case "COVERT_PASSAGE":
                IEnumerable<UnitState> stealth = star >= 4 ? Friendly(c).Where(CardApi.Eligible) : [source];
                foreach (var unit in stealth)
                {
                    if (!unit.RuntimeFlags.Add("stealth")) continue;
                    int bonus = CardApi.Round(unit.Attack * .3f);
                    unit.Attack += bonus;
                    unit.RuntimeInts["stealth_bonus"] = bonus;
                }
                break;
            case "BREAKER":
                bool first = c.State.RuntimeFlags.Add($"breaker_used:{c.OwnerDeck.OwnerId}");
                foreach (var unit in Friendly(c).Where(CardApi.Eligible))
                {
                    if (!unit.RuntimeInts.ContainsKey("breaker_bonus"))
                    {
                        int bonus = first ? unit.Attack : CardApi.Round(unit.Attack * .5f);
                        unit.RuntimeInts["breaker_bonus"] = bonus;
                        unit.Attack += bonus;
                    }
                    unit.RuntimeInts["breaker_rounds"] = Math.Max(first ? 0 : 2, unit.RuntimeInts.GetValueOrDefault("breaker_rounds"));
                }
                break;
            case "UNDERMINE":
                if (c.OpponentDeck.Hand.Count == 0)
                {
                    if (!c.State.TryArmUndermine(c.OpponentDeck.OwnerId, UndermineCount(star))) c.Cancelled = true;
                    break;
                }
                SelectDiscards(c, out var discarded);
                foreach (var held in discarded) CardApi.DiscardByEffect(c, c.OpponentDeck, held);
                break;
        }
        return true;
    }

    private static bool SelectCopies(CardExecutionContext c, out List<CardInstance> cards) =>
        CardApi.SelectCards(c, c.OpponentDeck.DiscardPile.TakeLast(3).Reverse(), 1,
            c.Source!.Star >= 5 ? 3 : c.Source.Star >= 4 ? 2 : 1, false, out cards);

    internal static int UndermineCount(int star) => star >= 3 ? 2 : 1;

    private static bool SelectDiscards(CardExecutionContext c, out List<CardInstance> cards) =>
        CardApi.SelectCards(c, c.OpponentDeck.Hand, 1, UndermineCount(c.Source!.Star), false, out cards);

    private static bool SelectBooks(CardExecutionContext c, out List<CardInstance> books, out List<UnitState> victims)
    {
        victims = [];
        if (!CardApi.SelectCards(c, c.OwnerDeck.DiscardPile, 1, 3, false, out books)) return false;
        if (c.Selection == null)
        {
            var candidates = Opposing(c).Where(CardApi.Eligible).ToArray();
            if (candidates.Length == 0) return false;
            for (int i = 0; i < books.Count; ++i) victims.Add(candidates[i % candidates.Length]);
            return true;
        }
        if (c.Selection.EnemySlots.Count != books.Count) return false;
        foreach (int slot in c.Selection.EnemySlots)
        {
            var unit = c.State.GetSlotUnit(c.OpponentDeck.OwnerId, slot);
            if (!CardApi.Eligible(unit) || !Opposing(c).Contains(unit!)) return false;
            victims.Add(unit!);
        }
        return true;
    }

    public static IReadOnlyList<string> TransferableBuffs(UnitState donor)
    {
        var keys = new List<string>();
        if (donor.RuntimeInts.GetValueOrDefault("charge_stacks") > 0) keys.Add("charge_stacks");
        if (donor.RuntimeFlags.Contains("stealth")) keys.Add("stealth");
        if (donor.RuntimeInts.ContainsKey("breaker_bonus")) keys.Add("breaker_bonus");
        if (donor.RuntimeInts.GetValueOrDefault("final_defense_turns") > 0) keys.Add("final_defense_turns");
        return keys;
    }

    private static UnitState BuffRecipient(CardExecutionContext c)
    {
        // 单位列表可能按部署顺序构造。攻击相同时以战场槽位为准，未绑定槽位的模拟对局沿用列表顺序。
        var friends = Friendly(c);
        var best = friends.Where(CardApi.Eligible).MaxBy(unit => unit.Attack)!;
        for (int slot = 0; slot < 5; slot++)
        {
            var candidate = c.State.GetSlotUnit(c.OwnerDeck.OwnerId, slot);
            if (candidate != null && candidate.Attack == best.Attack && CardApi.Eligible(candidate) && friends.Contains(candidate))
                return candidate;
        }
        return best;
    }

    private static bool SelectBuffs(CardExecutionContext c, out List<string> selected)
    {
        int limit = c.Source!.Star >= 4 ? 2 : 1;
        var available = TransferableBuffs(c.Target!);
        selected = c.Selection == null ? available.Take(limit).ToList() : c.Selection.SelectedCardIds;
        return selected.Count > 0 && selected.Count <= limit && selected.Distinct().Count() == selected.Count
            && selected.All(available.Contains);
    }

    private static void TransferBuff(UnitState from, UnitState to, string key)
    {
        var (bonusKey, timerKey, flag) = key switch
        {
            "charge_stacks" => ("charge_bonus", "charge_stacks", ""),
            "stealth" => ("stealth_bonus", "", "stealth"),
            "breaker_bonus" => ("breaker_bonus", "breaker_rounds", ""),
            "final_defense_turns" => ("final_defense_bonus", "final_defense_turns", "retaliation_immune"),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        // 不能按新持有者的攻击重算增益。替换已有同名状态时先摘掉旧数值，防止永久残留。
        from.RuntimeInts.Remove(bonusKey, out int bonus);
        to.RuntimeInts.Remove(bonusKey, out int previous);
        from.Attack = Math.Max(0, from.Attack - bonus);
        to.Attack = Math.Max(0, to.Attack - previous) + bonus;
        to.RuntimeInts[bonusKey] = bonus;
        if (timerKey.Length > 0 && from.RuntimeInts.Remove(timerKey, out var remaining))
            to.RuntimeInts[timerKey] = remaining;
        if (key == "final_defense_turns")
        {
            from.RuntimeFlags.Remove("final_defense_pending");
            to.RuntimeFlags.Add("final_defense_pending");
        }
        if (key == "breaker_bonus")
        {
            to.RuntimeInts.Remove("breaker_applied_round");
            if (from.RuntimeInts.Remove("breaker_applied_round", out int applied))
                to.RuntimeInts["breaker_applied_round"] = applied;
        }
        if (flag.Length > 0 && from.RuntimeFlags.Remove(flag)) to.RuntimeFlags.Add(flag);
    }

    private static bool Linked(UnitState unit) => unit.LinkTurns > 0;

    internal const int LinkDamage = 8;

    // AI 预估和正式结算使用同一组受伤者。一个人参与多组绑定时，每组记一次。
    internal static UnitState[] LinkedParticipants(BattleState state)
    {
        // 祭司链接只在发起者记录对手槽位。双向旧存档可能同时记录两端，按配对去重。
        var pairs = new HashSet<(UnitState, UnitState)>();
        var participants = new HashSet<UnitState>();
        var linked = state.PlayerUnits.Concat(state.EnemyUnits).Where(Linked).ToArray();
        foreach (var unit in linked)
        {
            bool player = state.PlayerUnits.Contains(unit);
            var other = state.GetSlotUnit(player ? "ai" : "player", unit.LinkedEnemy);
            if (other != null)
            {
                pairs.Add(player ? (unit, other) : (other, unit));
                participants.Add(unit);
                participants.Add(other);
            }
        }
        return pairs.SelectMany(p => new[] { p.Item1, p.Item2 })
            .Concat(linked.Where(unit => !participants.Contains(unit))).ToArray();
    }

    private static void BreakLinks(CardExecutionContext c, CardApi api)
    {
        var hits = LinkedParticipants(c.State);
        foreach (var unit in c.State.PlayerUnits.Concat(c.State.EnemyUnits).Where(Linked))
        {
            unit.LinkedEnemy = -1;
            unit.LinkTurns = 0;
        }
        foreach (var unit in hits) api.DealDamage(unit, LinkDamage, "STATUS");
        if (hits.Length > 0 && c.Source!.Star >= 3)
        {
            if (c.OwnerDeck.OwnerId == "player") c.State.PlayerActionPoints++;
            else c.State.EnemyActionPoints++;
        }
    }
}
