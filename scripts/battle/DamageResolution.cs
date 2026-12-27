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
    public static int ModifyNormalDamage(UnitState target, int amount)
    {
        float modifier = 1f;
        if (target.Id == "hero_role_1")
        {
            var health = (float)target.Hp / Math.Max(1, target.MaxHp);
            var armor = health <= .4f ? .1f : health <= .6f ? .25f : health <= .8f ? .5f : 1f;
            if (target.RuntimeFlags.Contains("arena_training_armor")) armor = Math.Max(.58f, armor);
            modifier *= armor;
        }
        return Math.Max(0, CardApi.Round(amount * modifier));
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
