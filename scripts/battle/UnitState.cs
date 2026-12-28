using System;
using System.Collections.Generic;

public readonly record struct StarReward(int Attack, int MaxHp, string? PreviousType, bool Retained = false);

public sealed class UnitState
{
    public ContentDefinition Definition { get; init; } = null!;
    public string Name { get; set; } = "";
    public int Number { get; init; }
    public string Type { get; set; } = "";
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Attack { get; set; }
    public int Exp { get; set; }
    public int ExpToStar { get; init; } = 6;
    public int Star { get; set; }
    public float RetaliationRatio { get; init; } = 0.5f;
    public int Cooldown { get; set; }
    public int SkillTurns { get; set; }
    public int TauntTurns { get; set; }
    public int FreeSelfCards { get; set; }
    public int DebuffTurns { get; set; }
    public int AttackRestore { get; set; }
    public int LinkTurns { get; set; }
    public float ShieldRatio { get; set; }
    public int ShieldTurns { get; set; }
    public int GrudgeStacks { get; set; }
    public int GrudgeAttackPenaltyPerStack { get; set; }
    public int CeasefireTurns { get; set; }
    public float DamageTakenMultiplier { get; set; } = 1f;
    public int LinkedEnemy { get; set; } = -1;
    public bool HasAttackedThisTurn { get; set; }
    public bool DeathHandled { get; set; }
    public bool CountsForOutcome { get; set; } = true;
    public bool TriggersHeroDeath { get; set; } = true;
    public bool CanAttack { get; set; } = true;
    public bool CanRetaliate { get; set; } = true;
    public bool CardTargetable { get; set; } = true;
    public int ExtraAttacksRemaining { get; set; }
    public int ShieldPoints { get; set; }
    public bool Alive => Hp > 0;
    public string Id => Definition?.id.ToString() ?? "summon_rabbit";

    // 临时效果原始值跟踪：首次临时修改时记录，恢复时使用，避免嵌套后恢复到中间状态。
    public string? OriginalType { get; set; }
    public int? OriginalAttack { get; set; }
    public Dictionary<string, int> RuntimeInts { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> RuntimeStrings { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RuntimeFlags { get; } = new(StringComparer.Ordinal);

    // 按档记录实际发放值。初始星级、天降神兵的临时星级不发放强化。
    public Dictionary<int, StarReward> StarRewards { get; } = [];

    public void GrantStarReward(int attack, int maxHp)
    {
        var priorType = Star == 6 ? OriginalType ?? Type : null;
        if (!StarRewards.TryAdd(Star, new(attack, maxHp, priorType))) return;
        if (OriginalAttack.HasValue) OriginalAttack += attack;
        else Attack += attack;
        MaxHp += maxHp;
        Hp += maxHp;
        if (Star == 6) SetPermanentType("无职业");
    }

    public void LowerStarTo(int target)
    {
        target = Math.Max(0, target);
        while (Star > target)
        {
            int tier = Star--;
            if (!StarRewards.TryGetValue(tier, out var reward) || reward.Retained) continue;
            StarRewards.Remove(tier);
            RevokeStarAttack(reward.Attack);
            MaxHp = Math.Max(1, MaxHp - reward.MaxHp);
            Hp = Math.Min(Hp, MaxHp);
            if (reward.PreviousType != null) SetPermanentType(reward.PreviousType);
        }
    }

    private void SetPermanentType(string type)
    {
        if (OriginalType != null) OriginalType = type;
        else Type = type;
    }

    private void RevokeStarAttack(int amount)
    {
        var attack = OriginalAttack ?? Attack;
        if (OriginalAttack.HasValue) OriginalAttack = Math.Max(0, attack - amount);
        else Attack = Math.Max(0, attack - amount);

        // 降星遇到临时减攻时，面板可能已经不足以扣满。溢出部分从待返还的减攻里扣，避免到期刷回攻击。
        int excess = amount - attack;
        if (excess <= 0) return;
        int Trim(int pending)
        {
            int cut = Math.Min(pending, excess);
            excess -= cut;
            return pending - cut;
        }
        if (RuntimeInts.TryGetValue("coercion_attack_loss", out int loss))
            RuntimeInts["coercion_attack_loss"] = Trim(loss);
        AttackRestore = Trim(AttackRestore);
        if (excess == 0 || GrudgeStacks == 0) return;
        int total = RuntimeInts.GetValueOrDefault("grudge_loss", GrudgeStacks * GrudgeAttackPenaltyPerStack);
        for (int stack = GrudgeStacks; stack > 0 && excess > 0; --stack)
        {
            string key = $"grudge_stack:{stack}";
            int before = RuntimeInts.GetValueOrDefault(key, GrudgeAttackPenaltyPerStack);
            RuntimeInts[key] = Trim(before);
            total -= before - RuntimeInts[key];
        }
        RuntimeInts["grudge_loss"] = Math.Max(0, total);
    }
}
