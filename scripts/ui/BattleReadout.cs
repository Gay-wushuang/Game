using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>战场及备战共用的一份分栏说明。只读取卡牌定义和允许公开的当前状态。</summary>
public static class BattleReadout
{
    private const string Mint = "7cf4da", Coral = "ff9c92", Gold = "ffda91", Lilac = "c9baff", Gray = "bdcce0";
    private static readonly Regex Figures = new(@"(?:[+−-]?\d+(?:\.\d+)?%?|X[+−-]\d+)", RegexOptions.CultureInvariant);

    public static string Escape(string value) => value.Replace("[", "[lb]");
    private static string Tint(string text, string color) => $"[color=#{color}]{text}[/color]";
    private static string Label(string name, string color) => Tint($"[b]{name}[/b]", color);
    private static string Line(string name, string text, string color = Mint) => $"{Label(name, color)}　{text}";

    // 隐藏的不只是正文，标题和费用同样不能暴露伏牌。
    public static bool MayRead(CardInstance card) => card.OwnerId is "player" or "catalog" || card.FaceUp;

    public static string Card(CardInstance card, int? effectiveCost = null, bool reference = false, string preview = "")
    {
        if (!MayRead(card)) return "对方尚未公开此牌";
        var definition = card.Definition;
        var passive = definition.card_kind == CardDefinition.CardKind.Passive;
        var parts = CardRuleLayout.Read(definition);
        var cost = CardTile.CostText(card);
        if (effectiveCost.HasValue)
            cost = cost == "X" ? $"X = {effectiveCost.Value}" : effectiveCost.Value.ToString();
        var kind = passive ? "被动锦囊" : "主动锦囊";
        var lines = new List<string> { $"{Label($"行动点 {cost}", Gold)}　{Tint(kind, Gray)}" };
        if (card.OwnerId == "player")
        {
            if (card.CooldownRemaining > 0) lines.Add(Line("冷却", $"还需等待 {card.CooldownRemaining} 回合", Coral));
            if (card.EmergencyUsed) lines.Add(Line("急救", "本局次数已用完", Coral));
            if (card.Zone == CardInstance.ZoneKind.Set)
            {
                if (card.RuntimeInts.TryGetValue("latent", out var left) && left > 0)
                    lines.Add(Line("潜伏", $"还需等待 {left} 个我方回合", Gold));
                if (card.RuntimeInts.TryGetValue("corrosion_count", out var ticks) && ticks > 0)
                    lines.Add(Line("进度", $"已发动 {ticks} 次", Gold));
                if (card.RuntimeFlags.Contains("chain_enhanced")) lines.Add(Line("连锁", "下次发动时额外生效一次"));
            }
        }

        var hasPreview = !passive && card.OwnerId == "player" && card.Zone == CardInstance.ZoneKind.Hand && preview.Length > 0;
        if (hasPreview)
        {
            lines.Add(Line("本次预计", Emphasize(FullText(preview), Gold)));
            if (reference) lines.Add(Label("基础规则", Gray));
        }
        var temporary = card.IsTemporaryCopy || card.ExileAtTurnEnd;
        if (reference)
        {
            // 原文另页查看，正文只出现一次。原文未说明的使用者或触发时机来自组件。
            if (CardRuleLayout.Context(definition, parts) is { } context) lines.Add(RuleLine(context));
            var raw = string.Concat(parts.Where(p => !temporary || p.Label != "去向").Select(p => p.Text));
            lines.Add(Emphasize(FullText(raw), Gold));
            foreach (var note in CardRuleLayout.AdditionalRules(definition, parts, true)) lines.Add(RuleLine(note));
        }
        else
        {
            // 选择使用者后，星级、目标与次数可能改变基础效果。保留预览未包含的条件和去向。
            var resolved = hasPreview && definition.components.Source.Selector == "SELECTED_ALLY";
            foreach (var part in CardRuleLayout.Ordered(definition, parts))
            {
                if (temporary && part.Label == "去向") continue;
                if (resolved && part.Label is not ("去向" or "限制" or "条件" or "叠加" or "结算" or "接收" or "规则")) continue;
                lines.Add(RuleLine(part));
            }
        }

        if (temporary)
            lines.Add(Line("副本", card.ExileAtTurnEnd ? "用后放逐，未用则在我方回合结束时放逐" : "用后放逐", Lilac));
        else if (definition.components.IsExplicit && !parts.Any(p => p.Label == "去向"))
        {
            var zone = definition.components.Lifecycle.OnResolve == CardLifecycleComponent.Exile ? "放逐区" : "弃牌堆";
            lines.Add(Line("去向", (passive ? "离开战门后进" : "结算后进") + zone, Gray));
        }
        if (card.ReturnToOriginalOwnerDiscardAtTurnEnd) lines.Add(Line("归还", "回合结束时回到原主弃牌堆", Lilac));
        if (reference)
        {
            var tags = definition.tags.Where(t => !t.StartsWith("扩展包", StringComparison.Ordinal)).Distinct().ToArray();
            if (tags.Length > 0) lines.Add(Line("关键词", Escape(string.Join("、", tags)), Gray));
            if (!string.IsNullOrWhiteSpace(definition.description) && !string.IsNullOrWhiteSpace(definition.rules_text)
                && definition.description != definition.rules_text)
                lines.Add(Line("说明", Escape(definition.description), Gray));
        }
        return string.Join("\n", lines);
    }

    private static string FullText(string text)
    {
        // 保留原规则中的数值、先后次序、触发和例外，仅展开程序缩写，并按整句换行。
        text = Regex.Replace(text, @"抽max\((\d+),X-(\d+)\)张牌", "抽 X − $2 张牌（最少 $1 张）");
        return text.Replace("（MaxHp）", "").Replace("AP奖励", "行动点").Replace("AP", "行动点")
            .Replace("HP", "生命").Replace("镜像安全的敌方被动", "允许复制的敌方伏牌")
            .Replace("复制原子效果", "复制本次发动的效果").Replace("最终生命伤害", "实际生命伤害")
            .Replace("。", "。\n").Trim();
    }

    private static string Emphasize(string text, string color) =>
        Figures.Replace(Escape(text), m => Tint(m.Value, color));

    private static string RuleLine(CardRuleLayout.Part part)
    {
        var color = part.Label switch
        {
            "代价" or "支付" or "限制" or "风险" => Coral,
            "目标" or "使用者" or "条件" or "触发" or "选择" or "或" or "时机" or "选牌" or "对方选" => Gold,
            "持续" or "叠加" or "特殊" or "冷却" or "特例" or "升星" => Lilac,
            "去向" or "顺序" or "位置" or "属性" => Gray,
            _ => Mint
        };
        return Line(part.Label, Emphasize(FullText(part.Brief), color == Coral ? Coral : Gold), color);
    }

    internal static string ArmorStatus(UnitState unit, int round)
    {
        var armor = DamageResolution.GuardArmor(unit, round);
        return unit.Alive && armor.Cap > 0 ? $"护甲减伤 {armor.Reduction}%（本轮上限 {armor.Cap}%）" : "";
    }

    // 战况、常驻状态和详情共用白名单。其余运行时键（包括未公开的伏牌信息）不透出。
    internal static readonly (string Key, string Label, string Suffix, BattleFeedback.Kind Effect)[] PublicSkillStates =
    [
        ("jade_stacks", "磐石", "层", BattleFeedback.Kind.Shield),
        ("jade_turns", "结界", "回合", BattleFeedback.Kind.Shield),
        ("venom", "鸩毒", "层", BattleFeedback.Kind.Debuff),
        ("sunburn", "灼烧", "层", BattleFeedback.Kind.Damage),
        ("dormant", "沉寂", "回合", BattleFeedback.Kind.Control),
        ("weakened", "普攻减半", "回合", BattleFeedback.Kind.Debuff)
    ];

    internal static readonly (string Key, string Label, string Detail, BattleFeedback.Kind Effect)[] PublicSkillFlags =
    [
        ("feather_guard", "免反伤", "本回合下次普攻免反伤", BattleFeedback.Kind.Shield),
        ("dormant_next", "将沉寂", "下回合无法普攻、反伤或使用技能", BattleFeedback.Kind.Control),
        ("weaken_next", "将衰弱", "下回合普攻伤害减半", BattleFeedback.Kind.Debuff)
    ];

    internal static string EffectDetail(UnitState unit, string key, string label, int count, string suffix)
    {
        var text = $"{label} {count} {suffix}";
        if (key is "venom" or "sunburn")
        {
            int total = 0, left = 0;
            for (int index = 0; index < count; index++)
            {
                int turns = unit.RuntimeInts.GetValueOrDefault($"{key}:{index}:turns");
                if (turns <= 0) continue;
                total += HeroEffects.TickDamage(unit, key, index);
                left = Math.Max(left, turns);
            }
            if (left > 0) text += $" · 回合末 {total} 伤害，最长 {left} 回合";
            if (key == "venom") text += $" · 普攻 −{count}";
        }
        return key switch
        {
            "jade_stacks" => $"{text} · 普通伤害 −{2 * count}，反伤 +{count}",
            "jade_turns" => $"{text} · 替队友分摊 35% 普攻",
            "dormant" => $"{text} · 禁用普攻、反伤和技能",
            _ => text
        };
    }

    public static string Unit(UnitState unit, bool enemy, bool priestLeader = false, bool heroActionsRestricted = false, int round = 1)
    {
        var lines = new List<string>
        {
            $"{Label("生命", Mint)} {unit.Hp} / {unit.MaxHp}　{Label("攻击", Gold)} {unit.Attack}"
        };
        if (unit.RuntimeInts.TryGetValue("formation_damage", out int formation) && formation != 0)
            lines.Add(Line("阵容", BattleRules.FormationText(formation) + "，不影响反伤和技能", formation > 0 ? Mint : Coral));
        if (unit.ShieldPoints > 0) lines.Add(Line("护盾", $"{unit.ShieldPoints} 点"));
        var type = Escape(unit.Type);
        if (!enemy && unit.Definition is HeroDefinition) type += $"　{unit.Star} 星　经验 {unit.Exp}/{unit.ExpToStar}";
        if (type.Length > 0) lines.Add(Tint(type, Gray));

        var limits = new List<string>();
        if (!unit.Alive) limits.Add("已击破");
        else if (heroActionsRestricted) limits.Add("囚笼 · 本阶段禁用普攻和主动技能，仍可打牌和设伏");
        else if (!unit.CanAttack || unit.RuntimeFlags.Contains("rest_no_attack")) limits.Add("无法普攻");
        else if (unit.HasAttackedThisTurn && unit.ExtraAttacksRemaining <= 0) limits.Add("本回合已攻击");
        if (!unit.CanRetaliate) limits.Add("无法反击");
        if (!unit.CardTargetable) limits.Add("锦囊不可指定");
        if (unit.CeasefireTurns > 0) limits.Add($"沉默 {unit.CeasefireTurns} 回合，不能用技能");
        if (unit.DebuffTurns > 0)
            limits.Add((unit.AttackRestore > 0 ? $"攻击 -{unit.AttackRestore}" : "减益") + $" · {unit.DebuffTurns} 回合");
        if (unit.GrudgeStacks > 0) limits.Add($"怨恨 {unit.GrudgeStacks} 层");
        var values = unit.RuntimeInts;
        if (values.TryGetValue("coercion_attack_loss", out var loss) && loss > 0) limits.Add($"本回合攻击 -{loss}");
        if (values.TryGetValue("flame_marks", out var flame) && flame > 0) limits.Add($"烈焰印记 {flame} 层");
        if (unit.DamageTakenMultiplier > 1) limits.Add($"受到普通伤害 +{Math.Round((unit.DamageTakenMultiplier - 1) * 100)}%");

        var buffs = new List<string>();
        foreach (var (key, label, suffix, effect) in PublicSkillStates)
        {
            if (!values.TryGetValue(key, out var count) || count <= 0) continue;
            var group = effect is BattleFeedback.Kind.Buff or BattleFeedback.Kind.Shield ? buffs : limits;
            group.Add(EffectDetail(unit, key, label, count, suffix));
        }
        foreach (var (key, _, detail, effect) in PublicSkillFlags)
            if (unit.RuntimeFlags.Contains(key))
                (effect is BattleFeedback.Kind.Buff or BattleFeedback.Kind.Shield ? buffs : limits).Add(detail);
        if (values.GetValueOrDefault("leader_counter") > 0) buffs.Add($"反伤 +{values["leader_counter"]} 点");
        var armor = ArmorStatus(unit, round);
        if (armor.Length > 0) buffs.Add(armor);
        var turnBonus = values.GetValueOrDefault("shared_fate_bonus") + values.GetValueOrDefault("sword_bonus");
        if (turnBonus > 0) buffs.Add($"本回合攻击 +{turnBonus}");
        if (!heroActionsRestricted && unit.ExtraAttacksRemaining > 0) buffs.Add($"额外普攻 {unit.ExtraAttacksRemaining} 次");
        if (unit.ShieldTurns > 0) buffs.Add($"护盾 {Math.Round(unit.ShieldRatio * 100)}% · {unit.ShieldTurns} 回合");
        if (unit.TauntTurns > 0) buffs.Add($"嘲讽 {unit.TauntTurns} 回合");
        if (unit.LinkTurns > 0) buffs.Add($"绑定 {unit.LinkTurns} 回合");
        if (unit.DamageTakenMultiplier < 1) buffs.Add($"受到普通伤害 -{Math.Round((1 - unit.DamageTakenMultiplier) * 100)}%");
        string Gain(string key) => values.GetValueOrDefault(key) is > 0 and var gain ? $"，攻击 +{gain}" : "";
        if (values.TryGetValue("charge_stacks", out var charge) && charge > 0)
            buffs.Add($"蓄力 {charge} 层{Gain("charge_bonus")}");
        if (values.TryGetValue("breaker_bonus", out var bonus))
        {
            int left = values.GetValueOrDefault("breaker_rounds");
            buffs.Add($"破局者　攻击 +{bonus}，" + (left > 0 ? $"剩 {left} 轮" : "至本回合结束"));
        }
        if (values.TryGetValue("cicada_rounds", out var escape))
        {
            int heal = CardApi.Round(unit.MaxHp * values.GetValueOrDefault("cicada_heal_pct", 15) / 100f);
            buffs.Add($"金蝉脱壳 · 挡一次致命伤并恢复 {heal} 生命" + (escape < 0 ? "" : $"，剩 {escape} 轮"));
        }
        if (values.TryGetValue("temporary_rounds", out var rounds) && rounds > 0) buffs.Add($"临时部署 {rounds} 轮");
        if (unit.RuntimeFlags.Contains("stealth")) buffs.Add($"本回合潜行{Gain("stealth_bonus")}");
        if (unit.RuntimeFlags.Contains("retaliation_immune"))
            buffs.Add(values.TryGetValue("final_defense_turns", out var turns)
                ? $"反伤免疫 {turns} 回合{Gain("final_defense_bonus")}" : "反伤免疫");
        if (enemy && unit.SkillTurns > 0 && unit.Definition is HeroDefinition { public_skill_status.Length: > 0 } publicHero)
            buffs.Add($"{Escape(publicHero.public_skill_status)} · 剩 {unit.SkillTurns} 回合");
        if (limits.Count > 0) lines.Add(Line("限制", string.Join("\n　　　", limits), Coral));
        if (buffs.Count > 0) lines.Add(Line("状态", string.Join("\n　　　", buffs)));

        // 敌方详情没有任何技能、经验、队长资料或内部标记的兜底展示。
        if (!enemy && unit.Definition is HeroDefinition hero)
        {
            if (unit.FreeSelfCards > 0) lines.Add(Line("免费", $"还能免费对自己使用 {unit.FreeSelfCards} 张锦囊", Gold));
            if (unit.SkillTurns > 0) lines.Add(Line("技能", $"效果还剩 {unit.SkillTurns} 回合", Lilac));
            if (unit.Cooldown > 0) lines.Add(Line("冷却", $"技能还需等待 {unit.Cooldown} 回合", Coral));
            AddAbilities(lines, hero, unit.Star, priestLeader);
        }
        return string.Join("\n", lines);
    }

    public static string Hero(HeroDefinition hero)
    {
        var lines = new List<string>
        {
            $"{hero.TypeName()}　{hero.initial_star} 星　生命 {hero.max_hp}　攻击 {hero.attack}"
        };
        if (!string.IsNullOrWhiteSpace(hero.description)) lines.Add(Escape(hero.description));
        AddAbilities(lines, hero, hero.initial_star, false);
        return string.Join("\n", lines);
    }

    private static void AddAbilities(List<string> lines, HeroDefinition hero, int starLevel, bool priestLeader)
    {
        void Add(string title, string text, string color)
        {
            if (!string.IsNullOrWhiteSpace(text)) lines.Add(Line(title, Escape(text), color));
        }
        if (hero.skill_ids.Length == 0)
        {
            Add("技能", hero.FirstSkillAt(starLevel), Gold);
            Add("技能二", hero.skill_2_text, Gold);
        }
        for (int i = 0; i < hero.skill_ids.Length; i++)
        {
            var cooldown = hero.CooldownAt(starLevel, priestLeader, i);
            var shared = hero.skill_ids.Length > 1 ? "共用冷却" : "冷却";
            Add($"{(i == 0 ? "Q" : "E")} {hero.SkillName(i)}", $"{hero.SkillCost(i)}费  {shared} {cooldown} 回合\n{hero.SkillText(i, starLevel)}", Gold);
        }
        Add("被动", hero.PassiveAt(starLevel), Mint);
        Add("任队长时", hero.leader_bonus_text, Lilac);
        var upgrades = new SortedDictionary<int, string>();
        foreach (var item in hero.star_progression_text.Split('；', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int suffix = item.IndexOf('星');
            if (suffix <= 0 || !int.TryParse(item[..suffix], out int level)) { Add("升星", item, Gray); continue; }
            upgrades[level] = item[(suffix + 1)..].Replace("自指锦囊免费", "对自己使用的锦囊免费")
                .Replace("逆克制反伤", "被克制时受到的反伤").Replace("无职业", "不再受职业克制");
        }
        foreach (int level in new[] { 1, 4, 6 })
        {
            int attack = hero.star_attack_choices.ElementAtOrDefault(level - 1);
            int hp = hero.star_hp_choices.ElementAtOrDefault(level - 1);
            if (attack <= 0 || hp <= 0) continue;
            var choice = $"攻击 +{attack}" + (level == 6 ? "，" : " 或 ") + $"生命上限 +{hp}";
            upgrades[level] = upgrades.TryGetValue(level, out var other) ? $"{choice}，{other}" : choice;
        }
        foreach (var (level, effect) in upgrades)
            Add($"{level}星", effect, level == starLevel ? Mint : Gray);
    }
}
