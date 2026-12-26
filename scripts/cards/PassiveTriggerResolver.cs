using System.Collections.Generic;
using System.Linq;

public sealed class PassiveTriggerResolver
{
    public IReadOnlyList<BattleState.PlacedPassive> Collect(BattleState state, string ownerId, string eventKey, PassiveEventContext? context = null)
    {
        var matches = state.MatchingPassives(ownerId, eventKey).OrderBy(placed => placed.SlotIndex).Where(placed => CanTrigger(placed, context, state)).ToList();
        foreach (var match in matches.Where(match => !StaysInGate(match.Card))) state.RemovePassive(match.Card);
        return matches;
    }

    public static bool StaysInGate(CardInstance card) => card.Definition.handler_key is "ONGOING_SHIELD" or "PREVENT_DISCARD"
        || ExpansionPassiveEffects.PersistentHandlers.Contains(card.Definition.handler_key);

    public static bool CanTrigger(BattleState.PlacedPassive placed, PassiveEventContext? context, BattleState state)
    {
        if (context == null) return true;
        return placed.Card.Definition.handler_key switch {
            "REDIRECT_ATTACK" or "REDIRECT_TO_ADJACENT" => HasRedirectTarget(context),
            "SUMMON_DELAYED_RABBIT" => context.EventKey != "ENEMY_SLOT_EMPTY" || context.SubjectSlotIndex >= 0,
            "BLOOD_SACRIFICE" => context.SubjectUnit is { Alive: false } && state.Passives.Any(p => p.OwnerId == placed.OwnerId && p.Card != placed.Card),
            "FINAL_DEFENSE" => (placed.OwnerId == "player" ? state.PlayerUnits : state.EnemyUnits).Count(u => u.Alive) == 1,
            "MUTUAL_DESTRUCTION" => !context.SuppressRecursiveResponses && context.AttackTarget is { Alive: true } target && context.PendingDamage >= target.Hp,
            "SUBSTITUTION" => !state.RuntimeFlags.Contains($"substitution_used:{placed.OwnerId}"),
            "MIRROR_ILLUSION" => !placed.Card.RuntimeStrings.ContainsKey("mirror_instance")
                && context.SubjectCard != null && ExpansionPassiveEffects.MirrorSafeHandlers.Contains(context.SubjectCard.Definition.handler_key)
                && state.Passives.Any(passive => passive.Card == context.SubjectCard),
            "REVIVE_WITH_PENALTY" => context.SubjectUnit is { Alive: false },
            _ => true,
        };
    }

    private static bool HasRedirectTarget(PassiveEventContext context)
    {
        if (context.AttackTargetSlot < 0) return false;
        return context.AliveAllySlots.Any(slot => slot != context.AttackTargetSlot);
    }

    public static bool CancelsEvent(CardDefinition definition, bool cancelledFlag = false) =>
        cancelledFlag;
}
