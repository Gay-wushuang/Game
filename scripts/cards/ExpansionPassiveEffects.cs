using System;
using System.Collections.Generic;
using System.Linq;

public static class ExpansionPassiveEffects
{
    public static readonly HashSet<string> Handlers = new(StringComparer.Ordinal) {
        "CHAIN_REACTION", "DELAYED_FUSE", "MIRROR_ILLUSION", "BLOOD_SACRIFICE", "DYING_WISH",
        "OVERLOAD_TURRET", "CORROSIVE_FOG", "SOUL_CONTRACT", "MUTUAL_DESTRUCTION", "SUBSTITUTION",
        "REWIND_TIME", "OPPORTUNISTIC_THEFT", "FINAL_DEFENSE", "ENERGY_SIPHON", "DRAGNET"
    };
    public static readonly HashSet<string> PersistentHandlers = new(StringComparer.Ordinal) { "DELAYED_FUSE", "MIRROR_ILLUSION", "CORROSIVE_FOG" };
    public static readonly HashSet<string> MirrorSafeHandlers = new(StringComparer.Ordinal) {
        "OVERLOAD_TURRET", "CORROSIVE_FOG", "DYING_WISH", "REWIND_TIME", "OPPORTUNISTIC_THEFT", "ENERGY_SIPHON", "DRAGNET"
    };

    public static CardInstance[] Sacrifices(BattleState state, string ownerId, CardInstance card) =>
        state.Passives.Where(p => p.OwnerId == ownerId && p.Card != card).OrderBy(p => p.SlotIndex).Select(p => p.Card).ToArray();

    public static bool Resolve(CardExecutionContext c, string handler)
    {
        if (!Handlers.Contains(handler)) return false;
        var evt = c.State.CurrentPassiveEvent;
        switch (handler)
        {
            case "CHAIN_REACTION":
                // Passives retains the setting order even when an earlier slot is reused.
                var candidate = c.State.Passives.FirstOrDefault(p => p.OwnerId == c.OwnerDeck.OwnerId && p.Card != c.Card
                    && PassiveTriggerResolver.CanChain(p.Card));
                candidate?.Card.RuntimeFlags.Add("chain_enhanced");
                break;
            case "DELAYED_FUSE":
                if (!BeginTick(c)) break;
                var left = c.Card.RuntimeInts.GetValueOrDefault("latent", 2) - 1;
                c.Card.RuntimeInts["latent"] = left;
                if (left == 0)
                {
                    c.State.RemovePassive(c.Card);
                    foreach (var unit in Heroes(Opposing(c))) DealNormalDamage(c, unit, 15);
                }
                break;
            case "MIRROR_ILLUSION":
                if (evt is { EventKey: "PASSIVE_SET", SubjectCard: { } subject } && subject.OwnerId != c.OwnerDeck.OwnerId
                    && subject.Definition.card_kind == CardDefinition.CardKind.Passive && MirrorSafeHandlers.Contains(subject.Definition.handler_key))
                    c.Card.RuntimeStrings.TryAdd("mirror_instance", subject.InstanceId);
                break;
            case "BLOOD_SACRIFICE":
                if (c.Target is not { Alive: false, TriggersHeroDeath: true } dead) break;
                var choices = Sacrifices(c.State, c.OwnerDeck.OwnerId, c.Card);
                var sacrifice = evt?.SacrificeCard ?? choices.FirstOrDefault();
                if (sacrifice == null || !choices.Contains(sacrifice)) break;
                c.State.RemovePassive(sacrifice);
                ExpireMirrors(c, sacrifice);
                PassiveTriggerResolver.FinishLeaving(c.OwnerDeck, sacrifice, resolved: false);
                dead.Hp = Math.Max(1, CardApi.Round(dead.MaxHp * .5f));
                dead.DeathHandled = false;
                dead.HasAttackedThisTurn = false;
                break;
            case "CORROSIVE_FOG":
                if (!BeginTick(c)) break;
                var count = c.Card.RuntimeInts.GetValueOrDefault("corrosion_count") + 1;
                c.Card.RuntimeInts["corrosion_count"] = count;
                if (count >= 3) c.State.RemovePassive(c.Card);
                if (count <= 3) ResolveAtomic(c, c.Card, handler, copy: false);
                break;
            case "SOUL_CONTRACT":
                if (evt?.SourceUnit is not { Alive: true } attacker || evt.PayContractWithLife == false)
                {
                    c.Cancelled = true;
                    break;
                }
                var life = (int)Math.Ceiling(attacker.Attack * .5);
                if (attacker.Hp <= life) c.Cancelled = true;
                else DamageResolution.Apply(new(attacker, attacker, c.Card, life, "LIFE_COST", true, true, true), life);
                break;
            case "MUTUAL_DESTRUCTION":
                if (evt == null || evt.SuppressRecursiveResponses ||
                    (evt.AttackTarget ?? evt.SubjectUnit) is not { Alive: true, CountsForOutcome: true } target ||
                    evt.PendingDamage < target.Hp) break;
                // The lost HP would be capped by remaining life, even on an overkill hit.
                c.Cancelled = true;
                var victim = evt.SubjectCard != null || evt.SourceUnit == null ? RandomEnemy(c) : evt.SourceUnit;
                if (victim is { Alive: true, CountsForOutcome: true }) DealNormalDamage(c, victim, target.Hp, suppress: true);
                break;
            case "SUBSTITUTION":
                if (PassiveTriggerResolver.SubstitutionTarget(c.State, c.OwnerDeck.OwnerId, evt) is not { } protectedHero) break;
                c.State.RuntimeFlags.Add($"substitution_used:{c.OwnerDeck.OwnerId}");
                c.Cancelled = true;
                protectedHero.ShieldPoints += CardApi.Round(protectedHero.MaxHp * CardApi.ParamFloat(c.Card.Definition, "shield_ratio", .25f));
                break;
            case "FINAL_DEFENSE":
                var living = Heroes(Friendly(c));
                if (living.Length != 1) break;
                var last = living[0];
                last.Hp = last.MaxHp;
                var gain = CardApi.Round(last.Attack * .5f);
                last.Attack += gain;
                last.RuntimeInts["final_defense_bonus"] = last.RuntimeInts.GetValueOrDefault("final_defense_bonus") + gain;
                last.RuntimeInts["final_defense_turns"] = 2;
                last.RuntimeFlags.Add("final_defense_pending");
                last.RuntimeFlags.Add("retaliation_immune");
                break;
            default:
                ResolveAtomic(c, c.Card, handler, copy: false);
                break;
        }
        return true;
    }

    private static bool BeginTick(CardExecutionContext c)
    {
        // Direct effect previews do not advance the live event clock.
        if (c.State.CurrentPassiveEvent == null) return true;
        if (c.Card.RuntimeInts.GetValueOrDefault("last_passive_turn", -1) == c.State.Turn) return false;
        c.Card.RuntimeInts["last_passive_turn"] = c.State.Turn;
        return true;
    }

    public static void CopyEffect(CardExecutionContext context, CardInstance subject)
    {
        var handler = subject.Definition.handler_key;
        if (MirrorSafeHandlers.Contains(handler)) ResolveAtomic(context, subject, handler, copy: true);
    }

    // Use the original tick's value without moving its counter, paying another cost or raising a response window.
    private static void ResolveAtomic(CardExecutionContext c, CardInstance subject, string handler, bool copy)
    {
        switch (handler)
        {
            case "DYING_WISH":
                foreach (var unit in Heroes(Friendly(c))) unit.Hp = Math.Min(unit.MaxHp, unit.Hp + 15);
                break;
            case "OVERLOAD_TURRET":
                if (RandomEnemy(c) is { } victim) DealNormalDamage(c, victim, 25, suppress: copy);
                if (!copy) AddNextBonus(c, -2);
                break;
            case "CORROSIVE_FOG":
                var amount = subject.RuntimeInts.GetValueOrDefault("corrosion_count", 1) switch { 1 => 3, 2 => 5, _ => 7 };
                foreach (var unit in Heroes(Opposing(c))) DealNormalDamage(c, unit, amount, suppress: copy);
                break;
            case "REWIND_TIME":
                var recovered = c.OwnerDeck.DiscardPile.LastOrDefault(card => card != c.Card);
                if (recovered == null || c.OwnerDeck.Hand.Count >= DeckState.HandLimit) break;
                c.OwnerDeck.DiscardPile.Remove(recovered);
                recovered.Zone = CardInstance.ZoneKind.Hand;
                recovered.FaceUp = c.OwnerDeck.OwnerId == "player";
                c.OwnerDeck.Hand.Add(recovered);
                break;
            case "OPPORTUNISTIC_THEFT":
                c.OpponentDeck.PrepareDrawPile();
                if (c.OpponentDeck.PeekPreparedTop() is { } original) CardApi.AddTemporaryCopy(c, original);
                break;
            case "ENERGY_SIPHON":
                if (c.OwnerDeck.OwnerId == "player") c.State.EnemyActionPoints = Math.Max(0, c.State.EnemyActionPoints - 1);
                else c.State.PlayerActionPoints = Math.Max(0, c.State.PlayerActionPoints - 1);
                AddNextBonus(c, 1);
                break;
            case "DRAGNET":
                var deck = c.OpponentDeck;
                if (deck.Hand.Count == 0) break;
                c.Cancelled = true;
                if (c.State.PreventsDiscard(deck.OwnerId)) break;
                CardApi.DiscardByEffect(c, deck, deck.Hand[c.State.Random.Next(deck.Hand.Count)]);
                break;
        }
    }

    public static void OnInvalidated(CardExecutionContext context)
    {
        var card = context.Card;
        var state = context.State;
        var previous = state.CurrentPassiveEvent;
        state.CurrentPassiveEvent = new()
        {
            EventKey = "REMOVED_FROM_GATE", SubjectCard = card, SubjectOwnerId = context.OwnerDeck.OwnerId,
            RemovedByOwnerId = context.OpponentDeck.OwnerId, RemovalReason = "COUNTER_PASSIVE_SET"
        };
        try
        {
            if (card.Definition.handler_key == "DYING_WISH")
            {
                Resolve(context, "DYING_WISH");
                PassiveTriggerResolver.ResolveChain(context);
                context.Log("「死不瞑目」离开战门前为己方存活英雄恢复生命。");
            }
            else if (card.Definition.handler_key == "DELAYED_FUSE")
            {
                foreach (var unit in Heroes(Friendly(context))) DealNormalDamage(context, unit, 15);
            }
            ExpireMirrors(context, card);
        }
        finally { state.CurrentPassiveEvent = previous; }
    }

    private static void ExpireMirrors(CardExecutionContext c, CardInstance subject)
    {
        var mirrors = c.State.Passives.Where(p => p.Card.RuntimeStrings.GetValueOrDefault("mirror_instance") == subject.InstanceId).ToArray();
        foreach (var mirror in mirrors)
        {
            c.State.RemovePassive(mirror.Card);
            var owner = mirror.OwnerId == "player" ? c.State.PlayerDeck : c.State.EnemyDeck;
            PassiveTriggerResolver.FinishLeaving(owner, mirror.Card, resolved: false);
            c.Log("「镜花水月」记录的伏牌提前离场，镜像失效。");
        }
    }

    private static UnitState[] Heroes(IEnumerable<UnitState> side) => side.Where(u => u.Alive && u.CountsForOutcome).ToArray();
    private static UnitState? RandomEnemy(CardExecutionContext c)
    {
        var candidates = Heroes(Opposing(c));
        return candidates.Length == 0 ? null : candidates[c.State.Random.Next(candidates.Length)];
    }
    private static List<UnitState> Friendly(CardExecutionContext c) => c.OwnerDeck.OwnerId == "player" ? c.State.PlayerUnits : c.State.EnemyUnits;
    private static List<UnitState> Opposing(CardExecutionContext c) => c.OwnerDeck.OwnerId == "player" ? c.State.EnemyUnits : c.State.PlayerUnits;
    private static void AddNextBonus(CardExecutionContext c, int amount)
    {
        if (c.OwnerDeck.OwnerId == "player") c.State.PlayerNextTurnBonus += amount;
        else c.State.EnemyNextTurnBonus += amount;
    }

    private static void DealNormalDamage(CardExecutionContext c, UnitState target, int amount, bool suppress = false)
    {
        if (!target.Alive) return;
        // 潜伏、侵蚀和反制描述伤害来源。它们都按普通伤害结算，仅复制与反制跳过新的响应窗口。
        var request = new DamageRequest(null, target, c.Card, amount, SuppressRecursiveResponses: suppress);
        var modified = DamageResolution.ModifyNormalDamage(target, amount, c.State.Turn);
        var result = suppress ? DamageResolution.Apply(request, modified) : c.ApplyDamage(request, modified);
        c.Log($"{c.Card.Definition.display_name} 对 {target.Name} 造成 {result.FinalHpDamage} 点伤害");
    }

}
