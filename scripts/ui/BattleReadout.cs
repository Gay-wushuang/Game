using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>战场及备战共用的一份分栏说明。只读取卡牌定义和允许公开的当前状态。</summary>
public static class BattleReadout
{
    private const string Mint = "7cf4da", Coral = "ff9c92", Gold = "ffda91", Lilac = "c9baff", Gray = "bdcce0";
    private static readonly Regex Figures = new(@"(?:[+-]?\d+(?:\.\d+)?%?|X[+-]\d+)", RegexOptions.CultureInvariant);

    public static string Escape(string value) => value.Replace("[", "[lb]");
    private static string Tint(string text, string color) => $"[color=#{color}]{text}[/color]";
    private static string Label(string name, string color) => Tint($"[b]{name}[/b]", color);
    private static string Line(string name, string text, string color = Mint) => $"{Label(name, color)}　{text}";

    // 隐藏的不只是正文，标题和费用同样不能暴露伏牌。
    public static bool MayRead(CardInstance card) => card.OwnerId is "player" or "catalog" || card.FaceUp;

    public static string Card(CardInstance card, int? effectiveCost = null, bool reference = false)
    {
        if (!MayRead(card)) return "对方尚未公开此牌";
        var definition = card.Definition;
        var passive = definition.card_kind == CardDefinition.CardKind.Passive;
        var parts = CardRuleLayout.Read(definition);
        var cost = CardTile.CostText(card);
        if (effectiveCost.HasValue)
            cost = cost == "X" ? $"X = {effectiveCost.Value}" : effectiveCost.Value.ToString();
        var lines = new List<string> { $"{Label($"{cost} AP", Gold)}　{(passive ? "被动锦囊 · 伏牌" : "主动锦囊")}" };

        if (card.OwnerId == "player")
        {
            if (card.CooldownRemaining > 0) lines.Add(Line("冷却", $"剩余 {card.CooldownRemaining} 回合", Coral));
            if (card.EmergencyUsed) lines.Add(Line("急救", "本局已用", Coral));
            if (card.Zone == CardInstance.ZoneKind.Set)
            {
                if (card.RuntimeInts.TryGetValue("latent", out var left) && left > 0)
                    lines.Add(Line("潜伏", $"剩余 {left} 个自身回合", Gold));
                if (card.RuntimeInts.TryGetValue("corrosion_count", out var ticks) && ticks > 0)
                    lines.Add(Line("进度", $"已触发 {ticks} 次", Gold));
                if (card.RuntimeFlags.Contains("chain_enhanced")) lines.Add(Line("状态", "连锁强化"));
            }
        }

        if (passive && !parts.Any(p => p.Label == "触发"))
        {
            var triggers = definition.trigger_keys.Select(Trigger).Where(t => t.Length > 0);
            var when = string.Join("、", triggers);
            if (when.Length > 0) lines.Add(Line("触发", when, Gold));
        }
        if (!passive && !parts.Any(p => p.Label == "目标"))
        {
            var target = Target(definition);
            if (target.Length > 0) lines.Add(Line("目标", target, Gold));
        }

        // 先给玩家看数值和限制，去向始终放在正文末尾。原规则中有去向时不再推断一条。
        var temporary = card.IsTemporaryCopy || card.ExileAtTurnEnd;
        var body = parts.Where(p => p.Label != "去向");
        // 召唤物的伤害和倒计时排在例外条款前面。同步生效的加成、代价并排读，时长及刷新规则紧随其后。
        if (!reference && parts.Any(p => p.Label == "自爆"))
            body = body.OrderBy(p => p.Label is "属性" or "限制" or "特殊");
        if (!reference && parts.Any(p => p.Label == "叠加") && parts.Any(p => p.Label == "代价"))
            body = body.OrderBy(p => p.Label switch { "增益" => 1, "代价" => 2, "持续" => 3, "叠加" => 4, _ => 0 });
        foreach (var part in body)
            lines.Add(RuleLine(part, reference));
        var destinations = parts.Where(p => p.Label == "去向").ToArray();
        if (temporary)
            lines.Add(Line("临时牌", card.ExileAtTurnEnd ? "用后放逐，未用则回合结束时放逐" : "用后放逐", Lilac));
        else if (destinations.Length != 0)
            foreach (var part in destinations) lines.Add(RuleLine(part, reference));
        else if (definition.components.IsExplicit)
        {
            var zone = definition.components.Lifecycle.OnResolve == CardLifecycleComponent.Exile ? "放逐区" : "弃牌堆";
            lines.Add(Line("去向", (passive ? "离开战门后进入" : "结算后进入") + zone, Gray));
        }
        if (card.ReturnToOriginalOwnerDiscardAtTurnEnd) lines.Add(Line("归还", "回合结束时回到原主弃牌堆", Lilac));
        if (reference && definition.tags.Length > 0)
            lines.Add(Line("关键词", Escape(string.Join("、", definition.tags)), Gray));
        if (reference && !string.IsNullOrWhiteSpace(definition.description) && !string.IsNullOrWhiteSpace(definition.rules_text)
            && definition.description != definition.rules_text)
            lines.Add(Line("说明", Escape(definition.description), Gray));
        return string.Join("\n", lines);
    }

    private static string RuleLine(CardRuleLayout.Part part, bool reference)
    {
        var color = part.Label switch
        {
            "代价" or "支付" or "限制" => Coral,
            "目标" or "条件" or "触发" or "选择" or "或" or "时机" => Gold,
            "持续" or "叠加" or "特殊" or "冷却" or "例外" => Lilac,
            "去向" or "轮次" or "范围" => Gray,
            _ => Mint
        };
        var text = CardRuleLayout.Wording(part, reference);
        return Line(part.Label, Figures.Replace(Escape(text), m => Tint(m.Value, color == Coral ? Coral : Gold)), color);
    }

    private static string Target(CardDefinition card)
    {
        if (card.target_key == "ALL_ENEMIES") return "敌方全体";
        var source = card.components.Source.Selector == "SELECTED_ALLY";
        var target = card.target_kind switch
        {
            CardDefinition.TargetKind.SelfHero => "自身英雄",
            CardDefinition.TargetKind.AllyHero => "我方英雄",
            CardDefinition.TargetKind.Enemy => "敌方英雄",
            CardDefinition.TargetKind.AnyUnit => "任意单位",
            CardDefinition.TargetKind.AllyEnemyPair => "我方与敌方英雄各一名",
            CardDefinition.TargetKind.AllEnemies => "敌方全体",
            CardDefinition.TargetKind.SelectCards => "选牌",
            CardDefinition.TargetKind.SelectCardsAndEnemies => "弃牌和敌方英雄",
            CardDefinition.TargetKind.SelectOpponentDiscard => "敌方弃牌堆",
            CardDefinition.TargetKind.SelectOpponentHand => "敌方手牌",
            CardDefinition.TargetKind.SetSlot => "英雄槽",
            _ => "无需指定"
        };
        if (!source || card.target_kind == CardDefinition.TargetKind.AllyEnemyPair) return target;
        return card.target_kind == CardDefinition.TargetKind.AllyHero ? "选我方英雄使用" : $"我方英雄 · {target}";
    }

    // 部分卡的文案只描述结算，时机来自 triggers.keys。未知键不以内部标识向玩家展示。
    private static string Trigger(string key) => key switch
    {
        "BEFORE_DAMAGE" => "我方英雄受伤前",
        "ON_PLACED" => "放置时",
        "ALLY_TURN_STARTED" => "我方回合开始时",
        "NEXT_ALLY_TURN_STARTED" => "我方下回合开始时",
        "ALLY_TURN_ENDED" => "我方回合结束时",
        "ENEMY_TURN_STARTED" => "敌方回合开始时",
        "ENEMY_BATTLE_PHASE_STARTED" => "敌方战斗阶段开始时",
        "PASSIVE_SET" => "敌方设置伏牌时",
        "HERO_DIED" => "我方英雄死亡时",
        "CARD_TARGETED" => "我方英雄被敌方锦囊指定时",
        "HAND_EMPTY" => "我方手牌为空时",
        "BEFORE_DRAW" => "敌方抽牌前",
        "BEFORE_ATTACK" => "敌方英雄攻击前",
        "ACTION_POINTS_ZERO" => "我方行动点归零时",
        "AFTER_CARD_RESOLVE" => "敌方主动锦囊结算后",
        "ENEMY_SLOT_EMPTY" => "敌方出现空位时",
        "REMOVED_FROM_GATE" => "离开战门时",
        _ => ""
    };

    public static string Unit(UnitState unit, bool enemy)
    {
        var lines = new List<string>
        {
            $"{Label("HP", Mint)} {unit.Hp} / {unit.MaxHp}　{Label("攻击", Gold)} {unit.Attack}"
        };
        if (unit.ShieldPoints > 0) lines.Add(Line("护盾", $"{unit.ShieldPoints} 点"));
        var type = Escape(unit.Type);
        if (!enemy && unit.Definition is HeroDefinition) type += $"　★{unit.Star}　经验 {unit.Exp} / {unit.ExpToStar}";
        if (type.Length > 0) lines.Add(Line("职业", type, Gray));

        var limits = new List<string>();
        if (!unit.Alive) limits.Add("已击破");
        else if (!unit.CanAttack || unit.RuntimeFlags.Contains("rest_no_attack")) limits.Add("无法普攻");
        else if (unit.HasAttackedThisTurn && unit.ExtraAttacksRemaining <= 0) limits.Add("本回合已攻击");
        if (!unit.CanRetaliate) limits.Add("无法反击");
        if (!unit.CardTargetable) limits.Add("锦囊不可指定");
        if (unit.CeasefireTurns > 0) limits.Add($"沉默 {unit.CeasefireTurns} 回合");
        if (unit.DebuffTurns > 0)
            limits.Add((unit.AttackRestore > 0 ? $"攻击 -{unit.AttackRestore}" : "减益") + $" · {unit.DebuffTurns} 回合");
        if (unit.GrudgeStacks > 0) limits.Add($"怨恨 {unit.GrudgeStacks} 层");
        var values = unit.RuntimeInts;
        if (values.TryGetValue("coercion_attack_loss", out var loss) && loss > 0) limits.Add($"本回合攻击 -{loss}");
        if (values.TryGetValue("flame_marks", out var flame) && flame > 0) limits.Add($"烈焰印记 {flame} 层");
        if (unit.DamageTakenMultiplier > 1) limits.Add($"受伤 +{Math.Round((unit.DamageTakenMultiplier - 1) * 100)}%");

        var buffs = new List<string>();
        var turnBonus = values.GetValueOrDefault("shared_fate_bonus") + values.GetValueOrDefault("sword_bonus");
        if (turnBonus > 0) buffs.Add($"本回合攻击 +{turnBonus}");
        if (unit.ExtraAttacksRemaining > 0) buffs.Add($"额外普攻 {unit.ExtraAttacksRemaining} 次");
        if (unit.ShieldTurns > 0) buffs.Add($"护盾 {Math.Round(unit.ShieldRatio * 100)}% · {unit.ShieldTurns} 回合");
        if (unit.TauntTurns > 0) buffs.Add($"嘲讽 {unit.TauntTurns} 回合");
        if (unit.LinkTurns > 0) buffs.Add($"绑定 {unit.LinkTurns} 回合");
        if (unit.DamageTakenMultiplier < 1) buffs.Add($"受伤 -{Math.Round((1 - unit.DamageTakenMultiplier) * 100)}%");
        if (values.TryGetValue("charge_stacks", out var charge) && charge > 0) buffs.Add($"蓄力 {charge} 层");
        if (values.TryGetValue("cicada_rounds", out var escape)) buffs.Add(escape < 0 ? "免疫下次致命伤害" : $"免死 {escape} 轮");
        if (values.TryGetValue("temporary_rounds", out var rounds) && rounds > 0) buffs.Add($"临时部署 {rounds} 轮");
        if (unit.RuntimeFlags.Contains("stealth")) buffs.Add("潜行");
        if (unit.RuntimeFlags.Contains("retaliation_immune"))
            buffs.Add(values.TryGetValue("final_defense_turns", out var turns) ? $"反伤免疫 {turns} 回合" : "反伤免疫");
        if (limits.Count > 0) lines.Add(Line("限制", string.Join("、", limits), Coral));
        if (buffs.Count > 0) lines.Add(Line("状态", string.Join("、", buffs)));
        if (limits.Count + buffs.Count == 0) lines.Add(Line("状态", "正常", Gray));

        // 敌方详情没有任何技能、经验、队长资料或内部标记的兜底展示。
        if (!enemy && unit.Definition is HeroDefinition hero)
        {
            if (unit.FreeSelfCards > 0) lines.Add(Line("自指免费", $"剩余 {unit.FreeSelfCards} 张", Gold));
            if (unit.SkillTurns > 0) lines.Add(Line("技能持续", $"{unit.SkillTurns} 回合", Lilac));
            if (unit.Cooldown > 0) lines.Add(Line("技能冷却", $"{unit.Cooldown} 回合", Coral));
            AddAbilities(lines, hero);
        }
        return string.Join("\n", lines);
    }

    public static string Hero(HeroDefinition hero)
    {
        var lines = new List<string>
        {
            $"{hero.TypeName()}　★{hero.initial_star}　HP {hero.max_hp}　攻击 {hero.attack}"
        };
        if (!string.IsNullOrWhiteSpace(hero.description)) lines.Add(Escape(hero.description));
        AddAbilities(lines, hero);
        return string.Join("\n", lines);
    }

    private static void AddAbilities(List<string> lines, HeroDefinition hero)
    {
        void Add(string title, string text, string color)
        {
            if (!string.IsNullOrWhiteSpace(text)) lines.Add(Line(title, Escape(text), color));
        }
        Add("技能一", hero.skill_1_text, Gold);
        Add("技能二", hero.skill_2_text, Gold);
        Add("被动", hero.passive_text, Mint);
        Add("队长", hero.leader_bonus_text, Lilac);
        Add("升星", hero.star_progression_text.Replace("；", "\n"), Gray);
    }
}
