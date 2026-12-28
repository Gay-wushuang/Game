using System;
using System.Collections.Generic;
using System.Linq;

public sealed class PassiveTriggerResolver
{
    public IReadOnlyList<BattleState.PlacedPassive> Collect(BattleState state, string ownerId, string eventKey, PassiveEventContext? context = null)
    {
        var matches = new List<BattleState.PlacedPassive>();
        foreach (var placed in state.MatchingPassives(ownerId, eventKey).ToArray())
        {
            if (!CanTrigger(placed, context, state)) continue;
            if (placed.Card.Definition.handler_key == "RESTRICT_HERO_ACTIONS"
                && matches.Any(p => p.Card.Definition.handler_key == "RESTRICT_HERO_ACTIONS")) continue;
            matches.Add(placed);
            if (!StaysInGate(placed.Card, eventKey)) state.RemovePassive(placed.Card);
            // A cancelled event cannot spend another response to the same damage or draw.
            if (placed.Card.Definition.handler_key is "CANCEL_DRAW" or "CANCEL_DAMAGE" or "SUBSTITUTION" or "MUTUAL_DESTRUCTION"
                or "COUNTER_PASSIVE_SET" or "SUMMON_DELAYED_RABBIT") break;
        }
        return matches;
    }

    public static bool StaysInGate(CardInstance card, string? eventKey = null) =>
        card.Definition.handler_key is "ONGOING_SHIELD" or "PREVENT_DISCARD"
        || card.Definition.handler_key == "DRAW_ON_PLACE_AND_NEXT" && eventKey == "ON_PLACED"
        || ExpansionPassiveEffects.PersistentHandlers.Contains(card.Definition.handler_key);

    public static bool CanTrigger(BattleState.PlacedPassive placed, PassiveEventContext? context, BattleState state)
    {
        var card = placed.Card;
        if (!card.CanPlay || !state.Passives.Contains(placed)) return false;
        if (context == null) return true;
        if (!card.Definition.trigger_keys.Contains(context.EventKey)) return false;
        var owner = placed.OwnerId;
        var player = owner == "player";
        var deck = player ? state.PlayerDeck : state.EnemyDeck;
        var subject = context.SubjectCard;
        var handler = card.Definition.handler_key;
        var damageTarget = context.AttackTarget ?? context.SubjectUnit;
        if (context.EventKey == "ON_PLACED" && subject != card) return false;
        if (context.EventKey == "BEFORE_DAMAGE" && (damageTarget is not { Alive: true, CountsForOutcome: true }
            || context.DamageTag is "TRUE" or "LIFE_COST")) return false;
        if (context.EventKey == "HERO_DIED" && context.SubjectUnit is not { Alive: false, TriggersHeroDeath: true }) return false;
        if (context.SubjectOwnerId.Length != 0)
        {
            var friendly = context.SubjectOwnerId == owner;
            if (context.EventKey is "PASSIVE_SET" or "BEFORE_DRAW" or "AFTER_CARD_RESOLVE" or "CARD_TARGETED"
                or "ENEMY_SLOT_EMPTY" or "ENEMY_TURN_STARTED" or "ENEMY_BATTLE_PHASE_STARTED" or "BEFORE_ATTACK")
            {
                if (friendly) return false;
            }
            else if (context.EventKey is "HAND_EMPTY" or "ACTION_POINTS_ZERO" or "HERO_DIED" or "ON_PLACED"
                or "ALLY_TURN_STARTED" or "NEXT_ALLY_TURN_STARTED" or "ALLY_TURN_ENDED")
            {
                if (!friendly) return false;
            }
        }
        if (context.EventKey == "PASSIVE_SET" &&
            !state.Passives.Any(p => p.OwnerId != owner && p.Card == subject)) return false;
        if (context.EventKey == "AFTER_CARD_RESOLVE" && subject?.Definition.card_kind != CardDefinition.CardKind.Active) return false;

        return handler switch
        {
            "RESTRICT_HERO_ACTIONS" => !state.HeroActionsRestricted(player ? "ai" : "player"),
            "EMERGENCY_DRAW" => deck.Hand.Count == 0,
            "GAMBLE_AP" => (player ? state.PlayerActionPoints : state.EnemyActionPoints) == 0,
            "HARD_CHOICE" => context.SubjectUnit is { Alive: true, CountsForOutcome: true } && subject != null,
            "COPY_AND_EXPIRE" => subject is { IsTemporaryCopy: false },
            "REDIRECT_ATTACK" or "REDIRECT_TO_ADJACENT" => HasRedirectTarget(context),
            "SUMMON_DELAYED_RABBIT" => context.SubjectSlotIndex is >= 0 and < 5 &&
                state.GetSlotUnit(context.SubjectOwnerId, context.SubjectSlotIndex)?.Alive != true &&
                !state.PendingSummons.Any(p => p.OwnerId == context.SubjectOwnerId && p.SlotIndex == context.SubjectSlotIndex),
            "FINAL_DEFENSE" => (player ? state.PlayerUnits : state.EnemyUnits).Count(u => u.Alive && u.CountsForOutcome) == 1,
            "MUTUAL_DESTRUCTION" => !context.SuppressRecursiveResponses && context.PendingDamage >= damageTarget!.Hp,
            "SUBSTITUTION" => SubstitutionTarget(state, owner, context) != null,
            "MIRROR_ILLUSION" => !card.RuntimeStrings.ContainsKey("mirror_instance")
                && subject != null && ExpansionPassiveEffects.MirrorSafeHandlers.Contains(subject.Definition.handler_key),
            "CORROSIVE_FOG" or "DELAYED_FUSE" => card.RuntimeInts.GetValueOrDefault("last_passive_turn", -1) != state.Turn,
            "SOUL_CONTRACT" => context.SourceUnit is { Alive: true, CountsForOutcome: true },
            "DYING_WISH" => subject == card && context.RemovedByOwnerId.Length > 0 && context.RemovedByOwnerId != owner,
            _ => true,
        };
    }

    // PendingDamage 已扣除护甲和护盾并计算易伤。判定与实际执行共用同一条件。
    internal static UnitState? SubstitutionTarget(BattleState state, string owner, PassiveEventContext? hit)
    {
        if (hit is not { EventKey: "BEFORE_DAMAGE", SuppressRecursiveResponses: false }
            || hit.DamageTag is "TRUE" or "LIFE_COST" || state.RuntimeFlags.Contains($"substitution_used:{owner}"))
            return null;
        var target = hit.AttackTarget ?? hit.SubjectUnit;
        return target is { Alive: true, CountsForOutcome: true } && hit.PendingDamage >= target.Hp ? target : null;
    }

    private static bool HasRedirectTarget(PassiveEventContext context) =>
        context.AttackTargetSlot >= 0 && context.RedirectSlot < 0 &&
        context.AliveAllySlots.Any(slot => slot != context.AttackTargetSlot);

    public static void FinishLeaving(DeckState owner, CardInstance card, bool resolved = true)
    {
        if (owner.DiscardPile.Contains(card) || owner.ExilePile.Contains(card)) return;
        card.RuntimeFlags.Remove("chain_enhanced");
        card.RuntimeStrings.Remove("mirror_instance");
        var definition = card.Definition;
        var exile = definition.components.Lifecycle.OnResolve == CardLifecycleComponent.Exile ||
            definition.effect_params.TryGetValue("post_zone", out var destination) && destination.AsString() == CardLifecycleComponent.Exile;
        if (card.IsTemporaryCopy || card.ExileAtTurnEnd || resolved && exile)
        {
            owner.Exile(card);
            return;
        }
        if (definition.effect_params.TryGetValue("cooldown_on_leave", out var cooldown))
            card.CooldownRemaining = Math.Max(card.CooldownRemaining, cooldown.AsInt32());
        owner.DiscardPlaced(card);
    }

    public static bool CanChain(CardInstance card) => !card.RuntimeFlags.Contains("chain_enhanced") &&
        (ExpansionPassiveEffects.MirrorSafeHandlers.Contains(card.Definition.handler_key)
            || card.Definition.handler_key is "ONGOING_SHIELD" or "INCREASE_NEXT_COST" or "GAMBLE_AP"
                or "COPY_AND_EXPIRE" or "DRAW_ON_PLACE_AND_NEXT" or "EMERGENCY_DRAW");

    public static bool ResolveChain(CardExecutionContext exec)
    {
        if (!exec.Card.RuntimeFlags.Remove("chain_enhanced")) return false;
        var handler = exec.Card.Definition.handler_key;
        if (ExpansionPassiveEffects.MirrorSafeHandlers.Contains(handler))
            ExpansionPassiveEffects.CopyEffect(exec, exec.Card);
        else if (handler is "ONGOING_SHIELD" or "INCREASE_NEXT_COST" or "GAMBLE_AP" or "COPY_AND_EXPIRE")
            new CardApi(exec).ResolveCardEffect(handler);
        else if (handler is "DRAW_ON_PLACE_AND_NEXT" or "EMERGENCY_DRAW")
        {
            // Copy the draw itself without opening another response window.
            exec.OwnerDeck.Draw(handler == "EMERGENCY_DRAW" ? 5 : 1);
        }
        return true;
    }

    public static bool CancelsEvent(CardDefinition definition, bool cancelledFlag = false) => cancelledFlag;
}
