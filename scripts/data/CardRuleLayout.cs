using System;
using System.Collections.Generic;

/// <summary>
/// 规则文案的分段标记。每条只指定首段类型和后续段的起始词，数值和正文均取自卡牌目录。
/// 段落保留标点，按顺序拼接能还原原文。文案不再匹配时整张回退，避免漏掉后半段规则。
/// </summary>
public static class CardRuleLayout
{
    public readonly record struct Part(string Label, string Text);
    private sealed record Layout(string First, params (string Start, string Label)[] Breaks);

    private static readonly Dictionary<string, Layout> Layouts = new(StringComparer.Ordinal)
    {
        ["TA-001"] = new("目标", ("敌方原牌", "效果"), ("我方生成", "增益"), ("临时复制使用", "复制牌")),
        ["TA-002"] = new("目标", ("使其立即", "增益")),
        ["TA-003"] = new("目标", ("回复其", "回复")),
        ["TA-004"] = new("持续", ("使敌方", "效果"), ("然后", "结束")),
        ["TA-005"] = new("目标", ("造成", "伤害")),
        ["TA-006"] = new("目标", ("获得其", "增益"), ("护盾持续", "持续")),
        ["TA-007"] = new("代价", ("有", "限制"), ("然后抽", "增益")),
        ["TA-008"] = new("支付", ("下回合", "增益")),
        ["TA-009"] = new("目标", ("本回合", "持续"), ("其受到", "代价"), ("当前攻击", "增益"), ("同名效果", "叠加")),
        ["TA-010"] = new("目标", ("本回合", "持续"), ("当前攻击", "增益"), ("且本回合", "增益")),
        ["TA-011"] = new("支付", ("抽max", "增益"), ("下回合", "代价")),
        ["TA-012"] = new("目标", ("获得", "效果"), ("每层", "叠加"), ("该英雄", "持续")),
        ["TA-013"] = new("检索", ("牌不足", "限制")),
        ["TA-014"] = new("目标", ("立即", "效果"), ("结算所在", "持续"), ("每个完整", "轮次")),
        ["TA-015"] = new("目标", ("造成", "伤害"), ("不可被", "特殊")),
        ["TA-016"] = new("目标", ("消耗当前", "代价"), ("对敌方", "伤害")),
        ["TA-017"] = new("持续", ("下一张", "增益"), ("若原费用", "特殊")),
        ["TA-018"] = new("增益", ("归零时", "触发")),
        ["TA-019"] = new("转移"),
        ["TA-020"] = new("代价", ("每张", "伤害")),
        ["TA-021"] = new("触发", ("免疫并", "增益"), ("持续", "持续")),
        ["TA-022"] = new("效果"),
        ["TA-023"] = new("效果", ("相关英雄", "代价")),
        ["TA-024"] = new("部署", ("经过", "持续")),
        ["TA-025"] = new("伤害", ("己方", "代价")),
        ["TA-026"] = new("检索", ("选择", "增益")),
        ["TA-027"] = new("回复", ("本回合", "代价")),
        ["TA-028"] = new("持续", ("获得", "增益")),
        ["TA-029"] = new("条件", ("己方全体", "增益"), ("至回合", "持续")),
        ["TA-030"] = new("检索", ("并选择", "效果")),

        ["TP-001"] = new("触发", ("阻止", "效果"), ("然后本牌", "去向")),
        ["TP-002"] = new("触发", ("使我方", "增益"), ("护盾可", "叠加"), ("本牌持续", "持续"), ("被揭穿", "去向")),
        ["TP-003"] = new("区域", ("敌方设置", "触发"), ("使其", "效果"), ("然后本牌", "去向"), ("优先", "顺序")),
        ["TP-004"] = new("触发", ("目标以", "复活"), ("随后", "代价"), ("触发后", "去向")),
        ["TP-005"] = new("触发", ("敌方选择", "选择"), ("或使", "或"), ("持续到", "持续"), ("敌方无", "限制"), ("结算后", "去向")),
        ["TP-006"] = new("触发", ("敌方下", "效果"), ("若该敌方", "持续"), ("结算后", "去向")),
        ["TP-007"] = new("触发", ("立即抽", "增益"), ("然后进入", "去向"), ("急救每局", "急救"), ("触发急救", "冷却"), ("正常伏牌", "特殊")),
        ["TP-008"] = new("触发", ("阻止", "效果"), ("然后本牌", "去向")),
        ["TP-009"] = new("触发", ("由我方", "目标"), ("将本次", "效果"), ("没有其他", "限制"), ("触发后", "去向")),
        ["TP-010"] = new("触发", ("跳过", "效果"), ("敌方仍", "限制"), ("结算后", "去向")),
        ["TP-011"] = new("触发", ("只要", "持续"), ("我方手牌", "增益"), ("包括", "范围"), ("正常打出", "例外"), ("被揭穿", "去向")),
        ["TP-012"] = new("触发", ("立即抽", "增益"), ("下一个", "后续"), ("然后本牌", "去向"), ("两次抽牌", "限制"), ("本牌被", "冷却")),
        ["TP-013"] = new("触发", ("：", "增益"), ("；", "代价"), ("结算后", "去向")),
        ["TP-014"] = new("触发", ("生成", "增益"), ("临时复制使用", "复制牌"), ("若手牌", "满手"), ("结算后", "去向")),
        ["TP-015"] = new("触发", ("在最左", "召唤"), ("然后本牌", "去向"), ("兔子HP", "属性"), ("不能攻击", "限制"), ("兔子占位", "特殊"), ("经过", "自爆")),
        ["TP-016"] = new("增益"),
        ["TP-017"] = new("持续", ("对敌方", "伤害")),
        ["TP-018"] = new("记录", ("并在其", "复制")),
        ["TP-019"] = new("代价", ("复活", "复活")),
        ["TP-020"] = new("触发", ("为己方", "回复")),
        ["TP-021"] = new("伤害", ("己方", "代价")),
        ["TP-022"] = new("持续", ("依次", "伤害")),
        ["TP-023"] = new("选择", ("或支付", "或")),
        ["TP-024"] = new("效果", ("并向", "反伤")),
        ["TP-025"] = new("限制", ("取消", "效果")),
        ["TP-026"] = new("时机", ("取回", "回收")),
        ["TP-027"] = new("复制"),
        ["TP-028"] = new("条件", ("回满", "增益"), ("并获得", "增益")),
        ["TP-029"] = new("效果", ("己方", "增益")),
        ["TP-030"] = new("条件", ("阻止", "效果"), ("并随机", "弃牌"))
    };

    public static IReadOnlyList<Part> Read(CardDefinition card)
    {
        var text = string.IsNullOrWhiteSpace(card.rules_text) ? card.description : card.rules_text;
        if (!Layouts.TryGetValue(card.design_code, out var layout)) return [new("规则", text)];
        var result = new List<Part>(layout.Breaks.Length + 1);
        var start = 0;
        var label = layout.First;
        foreach (var (marker, next) in layout.Breaks)
        {
            var at = text.IndexOf(marker, start, StringComparison.Ordinal);
            if (at <= start) return [new("规则", text)];
            result.Add(new(label, text[start..at]));
            start = at;
            label = next;
        }
        result.Add(new(label, text[start..]));
        return result;
    }

    /// <summary>仅压缩重复的段首词和常见术语，保留伤害类型、取整和持续时间。</summary>
    public static string Wording(Part part, bool reference)
    {
        var text = part.Text.Trim('，', '。', '：', '；', ' ');
        if (part.Label == "或" && text.StartsWith('或')) text = text[1..];
        if (part.Label == "去向" && text.StartsWith("然后", StringComparison.Ordinal)) text = text[2..];
        if (reference || part.Label == "规则") return text;

        if (part.Label == "触发" && text.EndsWith("时触发", StringComparison.Ordinal)) text = text[..^2];
        if (part.Label == "目标" && text.StartsWith("选择", StringComparison.Ordinal)) text = text[2..];
        if (part.Label == "持续" && text.StartsWith("持续", StringComparison.Ordinal)) text = text[2..];
        return text.Replace("（MaxHp）", "").Replace("，结果四舍五入", "（四舍五入）")
            .Replace("其受到的伤害提高", "受到伤害 +").Replace("当前攻击力提高", "当前攻击 +")
            .Replace("同名效果不叠加", "同名不叠加");
    }
}
