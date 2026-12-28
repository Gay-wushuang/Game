using System;
using System.Collections.Generic;

public sealed record DamageRequest(
    UnitState? Source,
    UnitState Target,
    CardInstance? Card,
    int Amount,
    string Tag = "NORMAL",
    bool BypassShield = false,
    bool IsLifeCost = false,
    bool SuppressRecursiveResponses = false);

public sealed record DamageResult(int Requested, int AfterModifiers, int AbsorbedByShield, int FinalHpDamage, bool Cancelled);

/// <summary>唯一的伤害数值提交入口；事件响应由调用者在提交前后编排。</summary>
public static class DamageResolution
{
    // 上限按整场轮次计算。换人、复活、读档或切换行动方均不会重置。
    private const int FullArmorRounds = 12;
    private const int MaxReduction = 50;
    private const int MinReductionCap = 40;
    private const int ReductionStep = 1;
    private const int ArenaReductionCap = 42;

    public static (int Reduction, int Cap) GuardArmor(UnitState target, int round)
    {
        if (target.Id != "hero_role_1") return (0, 0);
        int steps = Math.Clamp(Math.Max(1, round) - FullArmorRounds, 0, (MaxReduction - MinReductionCap) / ReductionStep);
        int cap = MaxReduction - steps * ReductionStep;
        if (target.RuntimeFlags.Contains("arena_training_armor")) cap = Math.Min(cap, ArenaReductionCap);
        long health = 100L * target.Hp;
        long max = Math.Max(1, target.MaxHp);
        int tier = health <= 40 * max ? MaxReduction : health <= 60 * max ? 35 : health <= 80 * max ? 20 : 0;
        return (Math.Min(tier, cap), cap);
    }

    public static int ModifyNormalDamage(UnitState target, int amount, int round)
    {
        // 整数百分比只在护甲结算后四舍五入一次，避免浮点误差把半点向下舍入。
        int reduction = GuardArmor(target, round).Reduction;
        if (target.Id == "hero_role_5") amount = Math.Max(0, amount - 2 * target.RuntimeInts.GetValueOrDefault("jade_stacks"));
        return (int)((Math.Max(0L, amount) * (100 - reduction) + 50) / 100);
    }

    // 甲胄先减免，护盾吸收后只放大穿透的普通伤害。预览和致命伤害判定共用这个顺序。
    public static int PreviewHpDamage(UnitState target, int modifiedAmount) =>
        Math.Max(0, CardApi.Round(Math.Max(0, modifiedAmount - target.ShieldPoints) * target.DamageTakenMultiplier));

    public static DamageResult Apply(DamageRequest request, int modifiedAmount, bool cancelled = false)
    {
        var requested = Math.Max(0, request.Amount);
        if (cancelled || requested == 0) return new(requested, 0, 0, 0, cancelled);
        var incoming = Math.Max(0, modifiedAmount);
        var absorbed = request.BypassShield ? 0 : Math.Min(request.Target.ShieldPoints, incoming);
        incoming = request.Tag == "NORMAL" && !request.BypassShield && !request.IsLifeCost
            ? PreviewHpDamage(request.Target, incoming) : incoming - absorbed;
        if (!request.IsLifeCost && request.Target.Alive && incoming >= request.Target.Hp && request.Target.RuntimeInts.Remove("cicada_rounds"))
        {
            var percent = request.Target.RuntimeInts.GetValueOrDefault("cicada_heal_pct", 15);
            request.Target.RuntimeInts.Remove("cicada_heal_pct");
            request.Target.Hp = Math.Min(request.Target.MaxHp, request.Target.Hp + CardApi.Round(request.Target.MaxHp * percent / 100f));
            return new(requested, 0, 0, 0, true);
        }
        request.Target.ShieldPoints -= absorbed;
        var hpLimit = request.IsLifeCost ? Math.Max(0, request.Target.Hp - 1) : request.Target.Hp;
        var applied = Math.Min(hpLimit, incoming);
        request.Target.Hp -= applied;
        return new(requested, modifiedAmount, absorbed, applied, false);
    }
}
