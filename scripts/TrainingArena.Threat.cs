using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    private int StandardAttackLimit => _turn <= 4 ? 1 : 2;
    private int ScenarioAttackLimit => _rules.EnemyAttacks > 0 ? _rules.EnemyAttacks : StandardAttackLimit;

    private string RefreshThreats()
    {
        foreach (var slot in _allies) slot.Threat = default;
        if (_battle.IsFinished || N<CheckButton>("DummyMode").ButtonPressed || _battle.HeroActionsRestricted("ai")) return "";
        var attackers = _enemies.Select(s => s.Unit).OfType<UnitState>().Where(u => CanAttack(u, true)).ToArray();
        var ap = CalculateNextTurnActionPoints(_battle.EnemyZeroNextTurnActionPoints, _battle.EnemyNextTurnActionPointsOverride,
            _battle.EnemyNextTurnBonus, _rules.EnemyStartingAp);
        if (IsTrainingDuel) ap += _enemies.Count(s => s.Unit is { Alive: true, Id: "hero_role_3" });
        var budget = Math.Min(ap, IsTrainingDuel || _relief != null ? StandardAttackLimit : ScenarioAttackLimit);
        var forced = TauntTarget(_allies);
        var summary = "";
        foreach (var slot in _allies)
        {
            if (slot.Unit is not { Alive: true } target || (forced != null && forced != slot)) continue;
            var guard = JadeWard(target, 100, _allies).Guard?.Unit;
            var (first, second) = ThreatPair(target, attackers, budget, _battle.Turn, guard);
            if (first == null) continue;
            string Describe(UnitState a) => $"{a.Name}（{BattleRules.GetRelation(a.Type, target.Type)}）";
            var label = second == null ? "一击危险" : "集火危险";
            var path = Describe(first) + (second == null ? "" : " → " + Describe(second));
            slot.Threat = (label, $"{target.Name} · {label}\n敌方普攻可击倒 · {path}\n按当前场面独立估算，不含手牌、技能与回合触发");
            summary += $"\n{target.Name} · {label} · {path}";
        }
        return summary.Length == 0 ? "" : "\n下回合普攻风险（各自独立，不含出牌和触发）" + summary;
    }

    // Only simulate incoming damage on scratch units. Previous turn attack flags reset at enemy start.
    internal static (UnitState? First, UnitState? Second) ThreatPair(UnitState target, UnitState[] attackers,
        int budget, int round, UnitState? guard = null)
    {
        if (budget < 1 || !target.Alive || attackers.Length == 0) return default;
        var victim = new UnitState { Definition = target.Definition };
        var protector = guard == null ? null : new UnitState { Definition = guard.Definition };
        static void Reset(UnitState src, UnitState dst)
        {
            dst.Hp = src.Hp;
            dst.MaxHp = src.MaxHp;
            dst.Star = src.Star;
            dst.ShieldPoints = src.ShieldPoints;
            dst.DamageTakenMultiplier = src.DamageTakenMultiplier;
            dst.RuntimeInts.Clear();
            foreach (var pair in src.RuntimeInts) dst.RuntimeInts.Add(pair.Key, pair.Value);
            if (src.RuntimeFlags.Contains("arena_training_armor")) dst.RuntimeFlags.Add("arena_training_armor");
        }
        void Hit(UnitState source, UnitState dest, int raw)
        {
            var modified = DamageResolution.ModifyNormalDamage(dest, raw, round);
            var loss = DamageResolution.Apply(new(source, dest, null, raw), modified).FinalHpDamage;
            if (loss > 0 && dest.Alive && dest.Id == "hero_role_5") AddStone(dest);
        }
        void Strike(UnitState source)
        {
            int raw = BattleRules.CalculateAttackValue(source, victim);
            int share = protector is { Alive: true } ? WardShare(raw) : 0;
            Hit(source, victim, raw - share);
            if (share > 0) Hit(source, protector!, share);
        }
        foreach (var a in attackers)
        {
            Reset(target, victim);
            if (guard != null) Reset(guard, protector!);
            Strike(a);
            if (!victim.Alive) return (a, null);
        }
        if (budget < 2) return default;
        foreach (var a in attackers)
        foreach (var b in attackers)
        {
            if (a == b) continue;
            Reset(target, victim);
            if (guard != null) Reset(guard, protector!);
            Strike(a);
            Strike(b);
            if (!victim.Alive) return (a, b);
        }
        return default;
    }
}