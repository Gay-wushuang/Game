using Godot;
using System.Collections.Generic;
using System.Linq;
using static BattleDecoration;
using Effect = BattleFeedback.Kind;

public partial class UnitSlot
{
    private readonly record struct StatusMark(Effect Glyph, Color Accent, string Label, string Detail, float Width, int Priority);
    private readonly List<StatusMark> _marks = [];
    private BattleFeedbackProfile _statusProfile = null!;
    private Control _statusStrip = null!;
    private bool _showingFeedback;
    internal (string? Label, string? Detail) Threat { get; set; }
    private int MarkFontSize => Mathf.Clamp(_statusProfile.mark_font_size, 14, 20);

    private void CreateStatusStrip()
    {
        _statusProfile = BattleFeedbackProfile.LoadDefault();
        _statusStrip = new Control { Name = "StatusStrip", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_statusStrip);
        _statusStrip.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _statusStrip.Draw += DrawStatusStrip;
        ItemRectChanged += _statusStrip.QueueRedraw;
    }

    internal void SetFeedbackVisible(bool visible)
    {
        _showingFeedback = visible;
        if (IsInstanceValid(_statusStrip)) UpdateStripVisibility();
    }

    private void UpdateStripVisibility()
    {
        _statusStrip.Visible = _statusProfile.show_marks && !_showInfo && !_showingFeedback && _marks.Count > 0;
        if (_statusStrip.Visible) _statusStrip.QueueRedraw();
    }

    private void RefreshStatusStrip()
    {
        _marks.Clear();
        // 指定目标和常驻战况使用原数值条。动作演出、部署时双方都收起状态。
        if (_interactionEnabled && !_placement && (_showInfo || _allowSkill) && Unit is { Alive: true } unit)
            ReadStatusMarks(unit);
        UpdateStripVisibility();
        if (_marks.Count == 0) return;

        var details = string.Join("\n", _marks.Select(m => m.Detail));
        // 沿用斜切画格的点击和悬停区域，溢出的标识也可读。
        _interactionArea.TooltipText = _interactionArea.TooltipText.Length == 0
            ? details : $"{_interactionArea.TooltipText}\n{details}";
    }

    private void ReadStatusMarks(UnitState unit)
    {
        void Mark(string key, Effect kind, string label, string detail, int? value = null)
        {
            var style = _statusProfile.Resolve(kind, "status:" + key);
            if (!style.Enabled) return;
            if (style.Label.Length > 0) label = style.Label.Replace("{value}", value?.ToString() ?? "");
            float width = 44 + _captionFont.GetStringSize(label, fontSize: MarkFontSize).X;
            int index = _marks.FindIndex(mark => mark.Priority < style.Priority);
            _marks.Insert(index < 0 ? _marks.Count : index, new(style.Glyph, style.Accent, label, detail, width, style.Priority));
        }
        void Timed(string key, Effect kind, string label, int count, string duration = "回合")
        {
            if (count > 0) Mark(key, kind, $"{label} {count}{duration}", $"{label} · 剩余 {count} {duration}", count);
        }

        // 只读取公开效果。未翻开的伏牌、敌方技能、冷却及未识别的运行时键均不展示。
        if (!Enemy && Threat is (string risk, string explanation))
            Mark("threat", Effect.Damage, risk, explanation);
        var stats = unit.RuntimeInts;
        if (_heroActionsRestricted) Mark("cage", Effect.Control, "囚笼", "本阶段禁用普攻和主动技能，仍可打牌和设伏");
        Timed("silence", Effect.Control, "沉默", unit.CeasefireTurns);
        if (unit.RuntimeFlags.Contains("rest_no_attack")) Mark("rest_no_attack", Effect.Control, "禁攻", "本回合无法普攻");
        if (unit.ShieldPoints > 0) Mark("shield", Effect.Shield, $"盾 {unit.ShieldPoints}", $"护盾 {unit.ShieldPoints} 点", unit.ShieldPoints);
        if (unit.ShieldTurns > 0) Mark("shield_turns", Effect.Shield, $"盾 {unit.ShieldTurns}回合",
            $"护盾 {unit.ShieldRatio:P0} · 剩余 {unit.ShieldTurns} 回合", unit.ShieldTurns);
        if (stats.TryGetValue("flame_marks", out int flame) && flame > 0)
            Mark("flame_marks", Effect.Damage, $"灼印 {flame}层", $"烈焰印记 {flame} 层", flame);
        foreach (var (key, label, suffix, effect) in BattleReadout.PublicSkillStates)
        {
            if (!stats.TryGetValue(key, out int count) || count <= 0) continue;
            var text = suffix.Length > 0 ? $"{label} {count}{suffix}" : label;
            Mark(key, effect, text, BattleReadout.EffectDetail(unit, key, label, count, suffix), count);
        }
        foreach (var (key, label, detail, effect) in BattleReadout.PublicSkillFlags)
            if (unit.RuntimeFlags.Contains(key)) Mark(key, effect, label, detail);
        if (unit.GrudgeStacks > 0) Mark("grudge", Effect.Debuff, $"怨恨 {unit.GrudgeStacks}层", $"怨恨 {unit.GrudgeStacks} 层", unit.GrudgeStacks);
        int bonus = stats.GetValueOrDefault("shared_fate_bonus") + stats.GetValueOrDefault("sword_bonus");
        if (bonus > 0) Mark("attack", Effect.Buff, $"攻击 +{bonus}", $"本回合攻击 +{bonus}", bonus);
        int percent = Mathf.RoundToInt((unit.DamageTakenMultiplier-1)*100);
        if (percent > 0) Mark("vulnerability", Effect.Debuff, $"易伤 {percent}%", $"受到伤害 +{percent}%", percent);
        if (percent < 0) Mark("reduction", Effect.Shield, $"减伤 {-percent}%", $"受到伤害 {percent}%", -percent);
        if (stats.TryGetValue("coercion_attack_loss", out int loss) && loss > 0)
            Mark("coercion", Effect.Debuff, $"攻击 -{loss}", $"本回合攻击 -{loss}", loss);
        Timed("weaken", Effect.Debuff, "虚弱", unit.DebuffTurns);
        if (stats.TryGetValue("charge_stacks", out int stacks) && stacks > 0)
            Mark("charge_stacks", Effect.Buff, $"蓄势 {stacks}层", $"蓄力 · 剩余 {stacks} 层", stacks);
        if (stats.TryGetValue("cicada_rounds", out int turns))
        {
            if (turns < 0) Mark("cicada_forever", Effect.Shield, "金蝉", "金蝉脱壳 · 免疫下次致命伤害");
            else Timed("cicada", Effect.Shield, "金蝉", turns, "轮");
        }
        if (!_heroActionsRestricted && unit.ExtraAttacksRemaining > 0)
            Mark("extra_attacks", Effect.Buff, $"追击 {unit.ExtraAttacksRemaining}次", $"额外普攻 {unit.ExtraAttacksRemaining} 次", unit.ExtraAttacksRemaining);
        if (unit.RuntimeFlags.Contains("stealth")) Mark("stealth", Effect.Buff, "潜行", "潜行 · 持续至回合结束");
        if (stats.ContainsKey("breaker_bonus"))
        {
            int rounds = stats.GetValueOrDefault("breaker_rounds");
            if (rounds > 0) Timed("breaker", Effect.Buff, "破局", rounds, "轮");
            else Mark("breaker", Effect.Buff, "破局", "破局 · 持续至回合结束");
        }
        if (unit.RuntimeFlags.Contains("retaliation_immune"))
        {
            int remaining = stats.GetValueOrDefault("final_defense_turns");
            if (remaining > 0) Timed("retaliation_immune", Effect.Shield, "免反伤", remaining);
            else Mark("retaliation_immune", Effect.Shield, "免反伤", "反伤免疫");
        }
        Timed("taunt", Effect.Buff, "嘲讽", unit.TauntTurns);
        Timed("link", Effect.Control, "绑定", unit.LinkTurns);
        Timed("temporary", Effect.Deploy, "临时", stats.GetValueOrDefault("temporary_rounds"), "轮");
        if (unit.Definition is HeroDefinition { public_skill_status.Length: > 0 } hero)
            Timed("skill", Effect.Buff, hero.public_skill_status, unit.SkillTurns);
        else if (!Enemy) Timed("skill", Effect.Buff, "技能持续", unit.SkillTurns);
    }

    private void DrawStatusStrip()
    {
        if (!Drawable || !Occupied || _marks.Count == 0) return;
        // 我方立绘允许越过中缝，敌方标识上移到肩部，避开越框的发饰和武器。
        float y = Enemy ? Cut(PortraitX) - Size.Y * .23f : Size.Y * .73f;
        float t = y / Size.Y;
        float left = Left(t) + 23, right = Right(t) - 23;
        float room = right - left;
        const int moreWidth = 44, gap = 6;
        if (room < moreWidth) return;

        int count = 0;
        float width = 0;
        foreach (var mark in _marks)
        {
            float next = width + mark.Width + (count > 0 ? gap : 0);
            float more = count + 1 < _marks.Count ? moreWidth + gap : 0;
            if (count == Mathf.Clamp(_statusProfile.max_marks, 1, 3) || next + more > room) break;
            width = next;
            count++;
        }
        if (count < _marks.Count) width += moreWidth + (count > 0 ? gap : 0);
        float x = Mathf.Clamp(PortraitX - width/2, left, right-width);
        for (int i = 0; i < count; i++)
        {
            var mark = _marks[i];
            DrawStatusChip(x, y, mark.Width, mark.Label, mark);
            x += mark.Width + gap;
        }
        if (count < _marks.Count) DrawStatusChip(x, y, moreWidth, $"+{_marks.Count-count}", null);
    }

    private void DrawStatusChip(float x, float y, float width, string label, StatusMark? mark)
    {
        var layer = _statusStrip;
        var ink = new Color(Ink, .94f);
        layer.DrawSetTransform(new Vector2(x,y).Round());
        layer.DrawColoredPolygon([new(6,-14),new(width,-14),new(width-6,14),new(0,14)], ink);
        if (mark is { } icon)
        {
            var accent = icon.Accent;
            layer.DrawColoredPolygon([new(7,-12),new(29,-12),new(24,12),new(2,12)], accent);
            layer.DrawString(_captionFont, new(32,7), label, HorizontalAlignment.Left, width-36, MarkFontSize, Paper);
            layer.DrawSetTransform(new Vector2(x+15,y).Round(), 0, Vector2.One*.54f);
            BattleFeedback.DrawGlyph(layer, Vector2.Zero, icon.Glyph, Ink);
        }
        else layer.DrawString(_captionFont, new(0,7), label, HorizontalAlignment.Center, width, MarkFontSize, Paper);
        layer.DrawSetTransformMatrix(Transform2D.Identity);
    }
}
