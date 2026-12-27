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
            Check(text.StartsWith(CardTile.CostText(card) + " AP", StringComparison.Ordinal), $"{code} 费用未置顶");
            Check(text.Contains(definition.card_kind == CardDefinition.CardKind.Active ? "目标" : "触发"), $"{code} 缺少目标或时机");
            Check(text.Split("去向　").Length == 2, $"{code} 去向缺失或重复");
            Check(!text.Contains("扩展包v2") && !text.Contains("关键词"), $"{code} 战场正文混入目录标签");
            var reference = Plain(BattleReadout.Card(card, reference: true));
            foreach (var part in parts)
            {
                var fragment = part.Text.Trim('，', '。', '：', '；', ' ');
                if (part.Label == "或" && fragment.StartsWith('或')) fragment = fragment[1..];
                if (part.Label == "去向" && fragment.StartsWith("然后", StringComparison.Ordinal)) fragment = fragment[2..];
                Check(reference.Contains(fragment), $"{code} 备战页遗漏 {fragment}");
            }
        }

        var shared = definitions.Single(d => d.design_code == "TA-009");
        var sample = new CardInstance(shared) { Zone = CardInstance.ZoneKind.Hand, CooldownRemaining = 2 };
        var brief = Plain(BattleReadout.Card(sample, 0));
        Check(brief.StartsWith("0 AP", StringComparison.Ordinal) && brief.Contains("剩余 2 回合"), "未采用实际费用及冷却");
        Check(brief.Contains("目标　1名我方英雄") && brief.Contains("持续　本回合") &&
            brief.Contains("代价　受到伤害 +20%") && brief.Contains("增益　当前攻击 +25%") &&
            brief.Contains("叠加　同名不叠加，只刷新持续时间"), "同甘共苦的增益、代价或刷新说明不完整");
        Check(brief.Split("25%").Length == 2, "战场重复显示卡牌说明");
        sample.IsTemporaryCopy = sample.ExileAtTurnEnd = true;
        var copy = Plain(BattleReadout.Card(sample));
        Check(copy.Contains("放逐") && !copy.Contains("弃牌堆"), "临时复制显示了原牌去向");
        var variable = new CardInstance(definitions.Single(d => d.cost_mode == "VARIABLE_AP" && d.design_code == "TA-008"));
        Check(Plain(BattleReadout.Card(variable, 4)).StartsWith("X = 4 AP", StringComparison.Ordinal), "X 费用缺少当前值");

        var enemy = new CardInstance(definitions.Single(d => d.design_code == "TP-017"), "ai") { Zone = CardInstance.ZoneKind.Set };
        enemy.RuntimeInts["latent"] = 1;
        Check(!BattleReadout.MayRead(enemy) && BattleReadout.Card(enemy) == "对方尚未公开此牌", "敌方暗牌泄露");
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
        Check(own.Contains("8 / 20") && own.Contains("护盾　9 点") && own.Contains("技能冷却　3 回合") &&
            own.Contains("怨恨 2 层") && own.Contains("沉默 1 回合") && own.Contains("蓄力 2 层") &&
            own.Contains(hero.skill_1_text) && !own.Contains("隐藏信息"), "己方血量、护盾、状态或技能不完整");
        unit.Hp = 5;
        unit.ShieldPoints = 0;
        var opponent = Plain(BattleReadout.Unit(unit, true));
        Check(opponent.Contains("5 / 20") && !opponent.Contains("护盾") && !opponent.Contains("隐藏") &&
            !opponent.Contains("技能冷却"), "旧面板数据未刷新或敌方技能泄露");
    }

    private static string Plain(string bbcode) => Regex.Replace(bbcode, @"\[/?(?:color(?:=#[a-f0-9]+)?|b)\]", "");
    private static void Check(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException("战斗说明 · " + reason);
    }
}
