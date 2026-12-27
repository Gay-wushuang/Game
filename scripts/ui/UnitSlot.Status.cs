using Godot;
using System.Collections.Generic;
using System.Linq;
using static BattleDecoration;
using Effect = BattleFeedback.Kind;

public partial class UnitSlot
{
    private readonly record struct StatusMark(Effect Kind, string Label, string Detail, float Width);
    private readonly List<StatusMark> _marks = [];
    private Control _statusStrip = null!;
    private bool _showingFeedback;
    private const int MarkFontSize = 18;

    private void CreateStatusStrip()
    {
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
        _statusStrip.Visible = !_showInfo && !_showingFeedback && _marks.Count > 0;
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
        void Mark(Effect kind, string label, string detail) =>
            _marks.Add(new(kind, label, detail, 44 + _captionFont.GetStringSize(label, fontSize: MarkFontSize).X));
        void Timed(Effect kind, string label, int count, string duration = "回合")
        {
            if (count > 0) Mark(kind, $"{label} {count}{duration}", $"{label} · 剩余 {count} {duration}");
        }

        // 只读取公开效果。未翻开的伏牌、敌方技能、冷却及未识别的运行时键均不展示。
        var stats = unit.RuntimeInts;
        Timed(Effect.Control, "沉默", unit.CeasefireTurns);
        if (unit.RuntimeFlags.Contains("rest_no_attack")) Mark(Effect.Control, "禁攻", "本回合无法普攻");
        if (unit.ShieldPoints > 0) Mark(Effect.Shield, $"盾 {unit.ShieldPoints}", $"护盾 {unit.ShieldPoints} 点");
        if (unit.ShieldTurns > 0) Mark(Effect.Shield, $"盾 {unit.ShieldTurns}回合",
            $"护盾 {unit.ShieldRatio:P0} · 剩余 {unit.ShieldTurns} 回合");
        if (stats.TryGetValue("flame_marks", out int flame) && flame > 0)
            Mark(Effect.Damage, $"灼印 {flame}层", $"烈焰印记 {flame} 层");
        if (unit.GrudgeStacks > 0) Mark(Effect.Debuff, $"怨恨 {unit.GrudgeStacks}层", $"怨恨 {unit.GrudgeStacks} 层");
        int bonus = stats.GetValueOrDefault("shared_fate_bonus") + stats.GetValueOrDefault("sword_bonus");
        if (bonus > 0) Mark(Effect.Buff, $"攻击 +{bonus}", $"本回合攻击 +{bonus}");
        int percent = Mathf.RoundToInt((unit.DamageTakenMultiplier-1)*100);
        if (percent > 0) Mark(Effect.Debuff, $"易伤 {percent}%", $"受到伤害 +{percent}%");
        if (percent < 0) Mark(Effect.Shield, $"减伤 {-percent}%", $"受到伤害 {percent}%");
        if (stats.TryGetValue("coercion_attack_loss", out int loss) && loss > 0)
            Mark(Effect.Debuff, $"攻击 -{loss}", $"本回合攻击 -{loss}");
        Timed(Effect.Debuff, "虚弱", unit.DebuffTurns);
        if (stats.TryGetValue("charge_stacks", out int stacks) && stacks > 0)
            Mark(Effect.Buff, $"蓄势 {stacks}层", $"蓄势待发 · 剩余 {stacks} 层");
        if (stats.TryGetValue("cicada_rounds", out int turns))
        {
            if (turns < 0) Mark(Effect.Shield, "替身", "免疫下次致命伤害");
            else Timed(Effect.Shield, "替身", turns, "轮");
        }
        if (unit.ExtraAttacksRemaining > 0)
            Mark(Effect.Buff, $"追击 {unit.ExtraAttacksRemaining}次", $"额外普攻 {unit.ExtraAttacksRemaining} 次");
        if (unit.RuntimeFlags.Contains("stealth")) Mark(Effect.Buff, "潜行", "潜行 · 持续至回合结束");
        if (stats.ContainsKey("breaker_bonus"))
        {
            int rounds = stats.GetValueOrDefault("breaker_rounds");
            if (rounds > 0) Timed(Effect.Buff, "破局", rounds, "轮");
            else Mark(Effect.Buff, "破局", "破局 · 持续至回合结束");
        }
        if (unit.RuntimeFlags.Contains("retaliation_immune"))
        {
            int remaining = stats.GetValueOrDefault("final_defense_turns");
            if (remaining > 0) Timed(Effect.Shield, "免反伤", remaining);
            else Mark(Effect.Shield, "免反伤", "反伤免疫");
        }
        Timed(Effect.Buff, "嘲讽", unit.TauntTurns);
        Timed(Effect.Control, "绑定", unit.LinkTurns);
        Timed(Effect.Deploy, "临时", stats.GetValueOrDefault("temporary_rounds"), "轮");
        if (!Enemy) Timed(Effect.Buff, "技能持续", unit.SkillTurns);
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
            if (count == 3 || next + more > room) break;
            width = next;
            count++;
        }
        if (count < _marks.Count) width += moreWidth + (count > 0 ? gap : 0);
        float x = Mathf.Clamp(PortraitX - width/2, left, right-width);
        for (int i = 0; i < count; i++)
        {
            var mark = _marks[i];
            DrawStatusChip(x, y, mark.Width, mark.Label, mark.Kind);
            x += mark.Width + gap;
        }
        if (count < _marks.Count) DrawStatusChip(x, y, moreWidth, $"+{_marks.Count-count}", null);
    }

    private void DrawStatusChip(float x, float y, float width, string label, Effect? kind)
    {
        var layer = _statusStrip;
        var ink = new Color(Ink, .94f);
        layer.DrawSetTransform(new Vector2(x,y).Round());
        layer.DrawColoredPolygon([new(6,-14),new(width,-14),new(width-6,14),new(0,14)], ink);
        if (kind is { } effect)
        {
            var accent = BattleFeedback.Accent(effect);
            layer.DrawColoredPolygon([new(7,-12),new(29,-12),new(24,12),new(2,12)], accent);
            layer.DrawString(_captionFont, new(32,7), label, HorizontalAlignment.Left, width-36, MarkFontSize, Paper);
            layer.DrawSetTransform(new Vector2(x+15,y).Round(), 0, Vector2.One*.54f);
            BattleFeedback.DrawGlyph(layer, Vector2.Zero, effect, Ink);
        }
        else layer.DrawString(_captionFont, new(0,7), label, HorizontalAlignment.Center, width, MarkFontSize, Paper);
        layer.DrawSetTransformMatrix(Transform2D.Identity);
    }
}
