using System;
using System.Collections.Generic;

// 每一层单独计时，复用单位的可存档字段。损伤来源记录英雄 ID，双方同名时按受击阵营反查。
internal static class HeroEffects
{
    public static readonly string[] Ailments = ["venom", "sunburn"];

    public static void Inflict(UnitState unit, UnitState source, string key, int amount, int turns, int count = 1)
    {
        if (!unit.Alive || !unit.CountsForOutcome || turns <= 0 || amount <= 0) return;
        int cap = key == "venom" && source.Star >= 2 ? 4 : 3;
        for (int i = 0; i < count; i++)
        {
            var data = unit.RuntimeInts;
            int active = data.GetValueOrDefault(key);
            int index = active;
            if (active >= cap)
            {
                // 优先保留余下总伤害更高的层。低伤的队长光环不能冲掉高伤初灼。
                index = 0;
                int Remaining(int j) => data.GetValueOrDefault($"{key}:{j}:turns") * data.GetValueOrDefault($"{key}:{j}:hit");
                for (int j = 1; j < active; j++) if (Remaining(j) < Remaining(index)) index = j;
                if (Remaining(index) > amount * turns) continue;
            }
            else data[key] = active + 1;
            data[$"{key}:{index}:turns"] = turns;
            data[$"{key}:{index}:hit"] = amount;
            unit.RuntimeStrings[$"{key}:{index}:source"] = unit == source ? "self" : source.Id;
        }
    }

    public static int TickDamage(UnitState unit, string key, int index)
    {
        var self = unit.RuntimeStrings.GetValueOrDefault($"{key}:{index}:source") == "self";
        int bonus = key == "sunburn" && !self && unit.RuntimeInts.GetValueOrDefault("flame_marks") > 0 ? 2 : 0;
        return unit.RuntimeInts.GetValueOrDefault($"{key}:{index}:hit") + bonus;
    }

    public static List<(int Damage, string Source)> TakeTicks(UnitState target, string key)
    {
        var result = new List<(int, string)>();
        var data = target.RuntimeInts;
        var origins = target.RuntimeStrings;
        int count = data.GetValueOrDefault(key), live = 0;
        for (int i = 0; i < count; i++)
        {
            int damage = TickDamage(target, key, i);
            data.Remove($"{key}:{i}:turns", out int turns);
            data.Remove($"{key}:{i}:hit", out int amount);
            origins.Remove($"{key}:{i}:source", out var source);
            if (turns < 1 || amount < 1) continue;
            result.Add((damage, source ?? ""));
            if (turns == 1) continue;
            data[$"{key}:{live}:turns"] = turns - 1;
            data[$"{key}:{live}:hit"] = amount;
            origins[$"{key}:{live}:source"] = source ?? "";
            live++;
        }
        if (live == 0) data.Remove(key);
        else data[key] = live;
        return result;
    }

    public static void StartTurn(UnitState unit)
    {
        var data = unit.RuntimeInts;
        foreach (string key in new[] { "jade_turns", "jade_stacks", "dormant", "weakened" })
            if (data.Remove(key, out int n) && n > 1) data[key] = n - 1;
        if (unit.RuntimeFlags.Remove("dormant_next")) data["dormant"] = 1;
        if (unit.RuntimeFlags.Remove("weaken_next")) data["weakened"] = 1;
    }

    public static int Pierce(UnitState attacker) => Math.Max(1, CardApi.Round(attacker.Attack * .7f));
}
