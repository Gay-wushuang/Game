using Godot;
using System.Collections.Generic;

public static class BattleRules
{
    private static readonly Dictionary<string, HashSet<string>> Counters = new()
    {
        ["先锋"] = new HashSet<string> { "刺客", "祭司" },
        ["刺客"] = new HashSet<string> { "斥候", "祭司" },
        ["斥候"] = new HashSet<string> { "先锋", "祭司" },
    };

    public static string GetRelation(string attackerType, string defenderType)
    {
        if (Counters.TryGetValue(attackerType, out var counteredTypes) && counteredTypes.Contains(defenderType))
            return "克制";
        if (Counters.TryGetValue(defenderType, out var attackerCounters) && attackerCounters.Contains(attackerType))
            return "被克制";
        return "中性";
    }

    public static int CalculateRetaliation(UnitState attacker, UnitState defender)
    {
        if (defender.RuntimeInts.GetValueOrDefault("dormant") > 0 || attacker.RuntimeFlags.Contains("feather_guard")) return 0;
        float v = defender.Attack * defender.RetaliationRatio;
        string relation = GetRelation(attacker.Type, defender.Type);
        
        if (relation == "克制")
            v *= 0.5f;
        else if (relation == "被克制")
        {
            v *= 1.5f;
            if (attacker.Star >= 3) v *= 0.75f;
        }
        
        return Mathf.RoundToInt(v) + defender.RuntimeInts.GetValueOrDefault("jade_stacks")
            + defender.RuntimeInts.GetValueOrDefault("leader_counter");
    }

    // 只看开局四人编队。牺牲、复活、转职、临时变更职业都不应改变阵容加成。
    public static int FormationDamage(IEnumerable<HeroDefinition> roster)
    {
        int size = 0, guards = 0, priests = 0;
        foreach (var hero in roster)
        {
            size++;
            if (hero.hero_type == HeroDefinition.HeroType.Vanguard) guards++;
            if (hero.hero_type == HeroDefinition.HeroType.Lawknoer) priests++;
        }
        return size == TrainingContent.TeamSize ? 6 * (1 - guards) + 2 * (priests - 1) : 0;
    }

    public static string FormationText(int bonus) => bonus == 0 ? "普攻不变" : $"普攻 {bonus:+0;-0}";

    public static int CalculateAttackValue(UnitState attacker, UnitState defender)
    {
        int v = attacker.Attack;
        
        if (attacker.Id == "hero_role_2")
        {
            v += 5;
            if (attacker.SkillTurns > 0) v += 8;
            if (attacker.Star >= 2 && defender.Hp * 2 < defender.MaxHp) v += 5;
        }
        
        v = System.Math.Max(0, v + attacker.RuntimeInts.GetValueOrDefault("formation_damage") - attacker.RuntimeInts.GetValueOrDefault("venom"));
        return attacker.RuntimeInts.GetValueOrDefault("weakened") > 0 ? (v + 1) / 2 : v;
    }
}
