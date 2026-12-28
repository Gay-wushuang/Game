using System;
using System.Linq;
using System.Text.RegularExpressions;

public static class ReadabilityP0Regression
{
    public static void Run()
    {
        var definitions = CardCatalog.Load();
        Check(definitions.Count == CardCatalog.V2ExpectedCount, "卡牌总数发生变化，请检查新增文案分段");
        foreach (var definition in definitions)
        {
            var parts = CardRuleLayout.Read(definition);
            var code = definition.design_code;
            Check(parts.All(p => p.Label != "规则" && !string.IsNullOrWhiteSpace(p.Text)), $"{code} 分段失配");
            Check(string.Concat(parts.Select(p => p.Text)) == definition.rules_text, $"{code} 分段后未能还原原文");
            var card = new CardInstance(definition);
            var text = Plain(BattleReadout.Card(card));
            Check(text.StartsWith("行动点 " + CardTile.CostText(card), StringComparison.Ordinal), $"{code} 费用未置顶");
            if (definition.card_kind == CardDefinition.CardKind.Passive)
                Check(text.Split("触发　").Length == 2, $"{code} 缺少时机或重复触发提示");
            else if (definition.components.Source.Selector == "SELECTED_ALLY")
                Check(text.Contains("目标　") || text.Contains("使用者　"), $"{code} 未说明选谁使用");
            Check(text.Split("去向　").Length == 2, $"{code} 去向缺失或重复");
            Check(!text.Contains("扩展包v2") && !text.Contains("关键词"), $"{code} 战场正文混入目录标签");
            var reference = Plain(BattleReadout.Card(card, reference: true));
            var summary = CardRuleLayout.Summary(definition);
            if (code == "TP-028")
                Check(text.Contains("随后第 2 个我方回合结束") && reference.Contains("随后第 2 个我方回合结束"),
                    "最终防线应在两种详情中注明触发回合不占用持续次数");
            foreach (var body in new[] { summary, text, reference })
            {
                Check(!Regex.IsMatch(body, @"#\d|MaxHp|max\(|原子效果|镜像安全|\bAP\b|\bHP\b|扩展包v2|　或或"),
                    $"{code} 混入占位符、程序术语或重复词");
            }
            foreach (var part in parts)
                Check(summary.Contains(part.Brief) && text.Contains(part.Brief), $"{code} 要点和选牌提示不一致");
            var numbers = Regex.Matches(definition.rules_text, @"\d+(?:\.\d+)?%?").Select(m => m.Value);
            foreach (var group in numbers.GroupBy(n => n))
                Check(Regex.Matches(reference, @"\d+(?:\.\d+)?%?").Count(m => m.Value == group.Key) >= group.Count(),
                    $"{code} 完整规则遗漏数值 {group.Key}");
            Check(text.Split('\n').All(line => line.Length < 42), $"{code} 要点缺少分行");
        }

        var shared = definitions.Single(d => d.design_code == "TA-009");
        var sample = new CardInstance(shared) { Zone = CardInstance.ZoneKind.Hand, CooldownRemaining = 2 };
        var brief = Plain(BattleReadout.Card(sample, 0));
        Check(brief.StartsWith("行动点 0", StringComparison.Ordinal) && brief.Contains("还需等待 2 回合"), "未采用实际费用及冷却");
        Check(brief.Contains("目标　我方 1 名英雄") && brief.Contains("持续　本回合") &&
            brief.Contains("代价　受到的普通伤害 +20%") && brief.Contains("增益　当前攻击力 +25%") &&
            brief.Contains("叠加　同名只刷新时长") && brief.IndexOf("增益", StringComparison.Ordinal) < brief.IndexOf("代价", StringComparison.Ordinal),
            "同甘共苦的增益、代价或刷新说明不完整");
        Check(brief.Split("25%").Length == 2, "战场重复显示卡牌说明");
        Check(Plain(BattleReadout.Card(sample, reference: true)).Contains("同名效果不叠加，只刷新持续时间"),
            "完整规则页丢失同名效果限制");
        using var changed = new CardDefinition {
            design_code = shared.design_code, rules_text = shared.rules_text.Replace("25%", "31%").Replace("20%", "17%")
        };
        Check(CardRuleLayout.Summary(changed).Contains("当前攻击力 +31%") &&
            CardRuleLayout.Summary(changed).Contains("受到的普通伤害 +17%"), "要点没有沿用最新规则中的增益与代价");
        var transfer = CardRuleLayout.Summary(definitions.Single(d => d.design_code == "TA-019"));
        Check(transfer.Contains("先选我方英雄，再选敌人") && transfer.Contains("攻击最高的存活英雄") &&
            transfer.Contains("并列取最左"), "移花接木未区分使用者与接收者");
        var rabbit = new CardInstance(definitions.Single(d => d.design_code == "TP-015"));
        var expanded = Plain(BattleReadout.Card(rabbit, reference: true));
        Check(expanded.Contains("不计英雄胜负") && expanded.Contains("不触发英雄死亡被动") &&
            expanded.Contains("不能攻击、反击或被锦囊指定"), "兔子占位、胜负和指定规则未保留");
        sample.IsTemporaryCopy = sample.ExileAtTurnEnd = true;
        var copy = Plain(BattleReadout.Card(sample));
        Check(copy.Contains("放逐") && !copy.Contains("弃牌堆"), "临时复制显示了原牌去向");
        var variable = new CardInstance(definitions.Single(d => d.cost_mode == "VARIABLE_AP" && d.design_code == "TA-008"));
        Check(Plain(BattleReadout.Card(variable, 4)).StartsWith("行动点 X = 4", StringComparison.Ordinal), "X 费用缺少当前值");

        var enemy = new CardInstance(definitions.Single(d => d.design_code == "TP-017"), "ai") { Zone = CardInstance.ZoneKind.Set };
        enemy.RuntimeInts["latent"] = 1;
        Check(!BattleReadout.MayRead(enemy) && BattleReadout.Card(enemy) == "对方尚未公开此牌", "敌方暗牌泄露");
        Check(BattleReadout.Card(enemy, 2, reference: true) == "对方尚未公开此牌", "完整规则页泄露暗牌");
        enemy.FaceUp = true;
        var publicCard = Plain(BattleReadout.Card(enemy));
        Check(publicCard.Contains("触发　我方回合结束时") && !publicCard.Contains("剩余 1"), "被动触发时机缺失或敌方内部计数泄露");

        using var amended = new CardDefinition { design_code = shared.design_code, rules_text = "文案更新 [特殊] 37%。" };
        var fallback = CardRuleLayout.Read(amended);
        Check(fallback.Count == 1 && fallback[0].Text == amended.rules_text &&
            BattleReadout.Card(new CardInstance(amended)).Contains("[lb]特殊]"), "新规则未回退为安全的完整原文");

        using var hero = new HeroDefinition {
            skill_1_text = "隐藏技能一", skill_2_text = "隐藏技能二", passive_text = "隐藏被动",
            leader_bonus_text = "隐藏队长", star_progression_text = "隐藏升星"
        };
        var unit = new HeroCardInstance(hero).Deploy();
        unit.Hp = 8;
        unit.MaxHp = 20;
        unit.ShieldPoints = 9;
        unit.GrudgeStacks = 2;
        unit.CeasefireTurns = 1;
        unit.Cooldown = 3;
        unit.RuntimeInts["charge_stacks"] = 2;
        unit.RuntimeStrings["private"] = "隐藏信息";
        var own = Plain(BattleReadout.Unit(unit, false));
        Check(own.Contains("8 / 20") && own.Contains("护盾　9 点") && own.Contains("技能还需等待 3 回合") &&
            own.Contains("怨恨 2 层") && own.Contains("沉默 1 回合") && own.Contains("蓄力 2 层") &&
            own.Contains(hero.skill_1_text) && !own.Contains("隐藏信息"), "己方血量、护盾、状态或技能不完整");
        unit.Hp = 5;
        unit.ShieldPoints = 0;
        var opponent = Plain(BattleReadout.Unit(unit, true));
        Check(opponent.Contains("5 / 20") && !opponent.Contains("护盾") && !opponent.Contains("隐藏") &&
            !opponent.Contains("技能还需等待"), "旧面板数据未刷新或敌方技能泄露");

        foreach (var definition in Godot.GD.Load<TrainingContent>("res://data/training_content.tres").heroes)
        {
            var profile = Plain(BattleReadout.Hero(definition));
            Check(profile.Contains(definition.skill_1_text) && profile.Contains(definition.passive_text) &&
                profile.Contains(definition.leader_bonus_text) && !profile.Contains("自指") && !profile.Contains("逆克制"),
                $"{definition.display_name} 的技能、被动、队长或升星说明不完整");
            var trained = new HeroCardInstance(definition, "player").Deploy();
            trained.Star = 5;
            trained.RuntimeInts["charge_stacks"] = 2;
            trained.RuntimeInts["charge_bonus"] = 3;
            var upgraded = Plain(BattleReadout.Unit(trained, false, true));
            Check(upgraded.Contains(definition.FirstSkillAt(5)) && upgraded.Contains(definition.PassiveAt(5))
                && upgraded.Contains($"{definition.CooldownAt(5, true)} 回合") && upgraded.Contains("蓄力 2 层，攻击 +3")
                && profile.Contains("1星") && profile.Contains("4星") && profile.Contains("6星"),
                $"{definition.display_name} 的升星、冷却或当前增益显示不符");
            var hidden = Plain(BattleReadout.Unit(new HeroCardInstance(definition, "ai").Deploy(), true));
            Check(!hidden.Contains(definition.skill_1_text) && !hidden.Contains(definition.passive_text) &&
                !hidden.Contains(definition.leader_bonus_text), $"{definition.display_name} 的敌方详情泄露完整技能");
        }
    }

    private static string Plain(string bbcode) => Regex.Replace(bbcode, @"\[/?(?:color(?:=#[a-f0-9]+)?|b)\]", "");
    private static void Check(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException("战斗说明 · " + reason);
    }
}
