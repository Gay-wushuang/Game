using Godot;
using System.Collections.Generic;
using static BattleDecoration;

/// <summary>战场的一层瞬时反馈。结算端传入已经公开的结果，表现不参与战斗时序。</summary>
public partial class BattleFeedback : Control
{
    public enum Kind { Damage, Heal, Shield, Buff, Debuff, Control, Cancel, Defeat, Deploy, Draw, Discard, Energy, Revive, Summon, Trigger }

    public readonly record struct Cue(UnitSlot? Target, Kind Effect, string Text, string Key = "");
    public event System.Action<Cue>? Published;

    private sealed class Notice(UnitSlot? slot, Kind kind, string text, Vector2 anchor, int lane, Font font,
        BattleFeedbackProfile.Style style)
    {
        public readonly BattleFeedbackProfile.Style Style = style;
        public readonly UnitSlot? Slot = slot;
        public readonly UnitState? Unit = slot?.Unit;
        public readonly Kind Effect = kind;
        public readonly string Text = text;
        public readonly int Lane = lane;
        public Vector2 Anchor = anchor;
        public float Age;
        public CardTile? Reveal;
        public readonly (int Size, float HalfWidth, float Baseline) Type = Measure(font, kind, text);

        private static (int, float, float) Measure(Font font, Kind kind, string text)
        {
            int size = kind is Kind.Damage or Kind.Heal ? 42 : 29;
            float width = font.GetStringSize(text, fontSize: size).X;
            if (width > 167)
            {
                size = Mathf.Max(16, Mathf.FloorToInt(size * 167 / width));
                width = font.GetStringSize(text, fontSize: size).X;
            }
            return (size, (Mathf.Clamp(width,54,167) + 78) * .5f,
                Mathf.Round(font.GetAscent(size) - font.GetHeight(size) * .5f));
        }
    }

    public BattleFeedbackProfile Profile { get; private set; } = null!;
    private float StrikeTime => BattleFeedbackProfile.Limit(Profile.strike_seconds, .1f, 1, .34f);
    private readonly List<Notice> _notices = [];
    private readonly List<(Vector2 From, Vector2 To, float Age)> _strikes = [];
    private Font _font = null!;
    public int ActiveCount => _notices.Count + _strikes.Count;
    public bool ReducedMotion { get; set; }

    public static BattleFeedback Attach(Control layer)
    {
        var feedback = new BattleFeedback { Name = "BattleFeedback", MouseFilter = MouseFilterEnum.Ignore };
        layer.AddChild(feedback);
        feedback.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        return feedback;
    }

    public override void _Ready()
    {
        Profile = BattleFeedbackProfile.LoadDefault();
        _font = new FontVariation
        {
            BaseFont = GetThemeDefaultFont(), VariationEmbolden = .65f,
            VariationTransform = new Transform2D(1, 0, .12f, 1, 0, 0)
        };
        SetProcess(false);
    }

    public void Clear()
    {
        _strikes.Clear();
        foreach (var n in _notices)
        {
            n.Reveal?.QueueFree();
            if (n.Slot is { } slot && IsInstanceValid(slot)) slot.SetFeedbackVisible(false);
        }
        _notices.Clear();
        SetProcess(false);
        QueueRedraw();
    }

    public override void _ExitTree() => Clear();

    // 以整个战场为参照记录落点，阵亡后即便画格收起，最后一击依旧可读。
    private Vector2 AnchorAt(UnitSlot? slot)
    {
        if (slot == null || !slot.IsInsideTree() || Size.X <= 0 || Size.Y <= 0)
            return new(.5f, .5f);
        var point = slot.Size * new Vector2(.5f, slot.Side == "enemy" ? .64f : .56f);
        return GetGlobalTransform().AffineInverse() * (slot.GetGlobalTransform() * point) / Size;
    }

    public void Play(UnitSlot? target, Kind kind, string text) => Publish(new(target, kind, text));

    // 一份公开结果只派发一次。牌实例用于选择样式，不把运行时数据当作文案或事件键。
    public void Publish(Cue cue, CardInstance? source = null)
    {
        if (string.IsNullOrWhiteSpace(cue.Text) || source is { FaceUp: false }) return;
        Schedule(cue, source);
    }

    // 抽牌与伤害响应必须同步返回给 Lua，已翻开的伏牌在画格左侧独立演出。
    public void RevealResponse(CardInstance card)
    {
        if (!card.FaceUp || _notices.Exists(item => item.Reveal?.Card == card)) return;
        var n = Schedule(new(null, Kind.Trigger, card.Definition.display_name, "response"), card);
        if (n == null) return;
        n.Anchor = new Vector2(.165f, .415f + n.Lane * .14f);
        n.Reveal = new CardTile
        {
            Size = CardTile.NativeSize, PivotOffset = CardTile.NativeSize / 2,
            MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled,
            MouseFilter = MouseFilterEnum.Ignore, FocusMode = FocusModeEnum.None
        };
        AddChild(n.Reveal);
        n.Reveal.Setup(card, showBack: !ReducedMotion);
        PositionResponse(n);
    }

    private float UiScale => Mathf.Clamp(Mathf.Min(Size.X / 1920, Size.Y / 875), .65f, 1.35f);
    private void PositionResponse(Notice n)
    {
        var tile = n.Reveal!;
        var flip = Mathf.Min(n.Style.Lifetime * .65f,
            BattleFeedbackProfile.Limit(Profile.response_flip_seconds, .05f, .5f, .2f));
        float progress = ReducedMotion ? 1 : Mathf.Clamp(n.Age / flip, 0, 1);
        if (tile.FaceDown && progress >= .5f) tile.Setup(tile.Card);
        float scale = BattleFeedbackProfile.Limit(Profile.response_scale, .25f, .6f, .44f);
        var center = n.Anchor * Size - Vector2.Right * (n.Type.HalfWidth * n.Style.Scale + 14 + tile.Size.X * scale / 2) * UiScale;
        tile.Position = (center - tile.PivotOffset).Round();
        tile.Scale = new Vector2(Mathf.Max(.02f, Mathf.Abs(1 - 2 * progress)), 1) * (scale * UiScale);
        tile.Modulate = new Color(Colors.White, 1 - Mathf.SmoothStep(n.Style.FadeStart, 1, n.Age / n.Style.Lifetime));
    }

    private Notice? Schedule(Cue cue, CardInstance? source)
    {
        var (target, kind, text, key) = cue;
        var style = Profile.Resolve(kind, key, source?.Definition);
        if (!style.Enabled) return null;
        // 低优先级的附加说明不能挤掉同一目标的伤害、击破等主要信息。
        var used = 0;
        Notice? first = null;
        foreach (var notice in _notices)
        {
            if (notice.Slot != target || (kind == Kind.Trigger) != (notice.Effect == Kind.Trigger)) continue;
            used |= 1 << notice.Lane;
            if (first == null || notice.Style.Priority < first.Style.Priority) first = notice;
        }
        int lane = 0;
        while ((used & (1 << lane)) != 0) lane++;
        if (lane >= Mathf.Clamp(Profile.max_notices, 1, 3) && first != null)
        {
            if (first.Style.Priority > style.Priority) return null;
            lane = first.Lane;
            first.Reveal?.QueueFree();
            _notices.Remove(first);
        }
        var next = new Notice(target, kind, text, AnchorAt(target), lane, _font, style);
        _notices.Add(next);
        if (first == null) target?.SetFeedbackVisible(true);
        Published?.Invoke(cue);
        SetProcess(true);
        QueueRedraw();
        return next;
    }

    public void Strike(UnitSlot source, UnitSlot target)
    {
        if (ReducedMotion || source == target) return;
        _strikes.Add((AnchorAt(source), AnchorAt(target), 0));
        SetProcess(true);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        for (int i = _strikes.Count - 1; i >= 0; i--)
        {
            var (from, to, age) = _strikes[i];
            age += (float)delta;
            if (age >= StrikeTime || ReducedMotion) _strikes.RemoveAt(i);
            else _strikes[i] = (from, to, age);
        }
        for (int i = _notices.Count - 1; i >= 0; i--)
        {
            var notice = _notices[i];
            notice.Age += (float)delta;
            if (notice.Age >= notice.Style.Lifetime)
            {
                notice.Reveal?.QueueFree();
                _notices.RemoveAt(i);
                if (notice.Slot is { } owner && IsInstanceValid(owner) && !_notices.Exists(n => n.Slot == owner))
                    owner.SetFeedbackVisible(false);
            }
            else if (notice.Reveal != null) PositionResponse(notice);
            else if (notice.Slot is { } slot && IsInstanceValid(slot) && slot.IsVisibleInTree()
                && slot.Unit == notice.Unit && notice.Unit?.Alive == true && notice.Effect != Kind.Defeat)
                notice.Anchor = AnchorAt(slot);
        }
        QueueRedraw();
        if (ActiveCount == 0) SetProcess(false);
    }

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var scale = UiScale;
        if (!ReducedMotion)
        {
            foreach (var (from, to, age) in _strikes)
                DrawStrike(from * Size, to * Size, age / StrikeTime, scale);
            // 先画所有冲击线和碎片，避免群体牌效盖住别人的数字。
            foreach (var n in _notices)
            {
                if (n.Effect == Kind.Trigger || (n.Lane != 0 && n.Effect != Kind.Defeat) || n.Age >= n.Style.BurstTime) continue;
                DrawSetTransform(n.Anchor * Size, 0, Vector2.One * scale * n.Style.Scale);
                DrawBurst(n.Style, n.Age / n.Style.BurstTime);
            }
        }
        foreach (var n in _notices) DrawTicket(n, scale);
        DrawSetTransformMatrix(Transform2D.Identity);
    }

    internal static Color Accent(Kind kind) => kind switch
    {
        Kind.Damage or Kind.Defeat => Foe,
        Kind.Shield => new("8ed8ff"),
        Kind.Buff or Kind.Energy or Kind.Trigger => new("ffda86"),
        Kind.Debuff or Kind.Control => new("cfb5ff"),
        Kind.Cancel or Kind.Discard => new("ffa1a9"),
        _ => Ally
    };

    private void DrawTicket(Notice n, float scale)
    {
        if (n.Reveal is { FaceDown: true }) return;
        float t = n.Age / n.Style.Lifetime;
        float opacity = 1 - Mathf.SmoothStep(n.Style.FadeStart, 1, t);
        float arrive = ReducedMotion ? 1 : BattleFeedbackProfile.Sample(n.Style.EnterCurve, t/n.Style.Arrival,
            Mathf.SmoothStep(0, n.Style.Arrival, t));
        var center = n.Anchor * Size;
        int lane = n.Lane switch { 1 => 1, 2 => -1, _ => 0 };
        // 全局资源变动沿中缝横排，不占据上下两排角色的叠层空间。
        if (n.Effect != Kind.Trigger)
            center += (n.Slot == null ? Vector2.Right * 288 : Vector2.Down * 66) * lane * scale;
        if (!ReducedMotion) center += new Vector2(n.Style.Travel.X * (1 - arrive), n.Style.Travel.Y * (.5f - t)) * scale;
        scale *= n.Style.Scale;
        var tone = new Color(n.Style.Accent, opacity);
        var ink = new Color(Ink, opacity);
        var paper = new Color(Paper, opacity);
        var (fontSize, half, baseline) = n.Type;
        // 上排需给伏牌书与待命书签留位置，下排仍对准第一列角色。
        float margin = (half + 12) * scale;
        float left = n.Anchor.Y < .5f ? Mathf.Min(Size.X * .12f, 214) : 0;
        center.X = Mathf.Clamp(center.X, left + margin, Size.X - margin);
        center.Y = Mathf.Clamp(center.Y, 36 * scale, Size.Y - 36 * scale);
        DrawSetTransform(center.Round(), -.042f, Vector2.One * scale);
        DrawColoredPolygon([new(-half+4,-19),new(half+10,-22),new(half-4,31),new(-half-6,32)], new Color(Ink,.46f*opacity));
        DrawColoredPolygon([new(-half,-25),new(half+6,-27),new(half-8,25),new(-half-11,26)], ink);
        DrawColoredPolygon([new(-half+3,-21),new(-half+48,-21),new(-half+38,22),new(-half-6,22)], tone);
        DrawColoredPolygon([new(half+12,-27),new(half+16,-27),new(half+2,14)], tone);
        DrawColoredPolygon([new(half-9,21),new(half-10,25),new(-half+42,25)], tone);
        DrawString(_font, new(-half+47, baseline), n.Text, HorizontalAlignment.Center,
            half*2-70, fontSize, n.Effect == Kind.Defeat ? tone : paper);
        DrawGlyph(this, new Vector2(21-half,0), n.Style.Glyph, ink);
    }

    internal static void DrawGlyph(CanvasItem layer, Vector2 p, Kind kind, Color ink)
    {
        void Line(float x, float y, float u, float v, float width = 5) =>
            layer.DrawLine(p + new Vector2(x,y), p + new Vector2(u,v), ink, width, true);
        switch (kind)
        {
            case Kind.Trigger:
                Line(-7,10,-4,-11,3); Line(-4,-11,10,-11,3); Line(10,-11,7,10,3); Line(7,10,-7,10,3);
                Line(-2,0,5,0,3);
                break;
            case Kind.Heal:
            case Kind.Revive:
                Line(0,-12,0,12,7); Line(-12,0,12,0,7);
                break;
            case Kind.Shield:
                layer.DrawColoredPolygon([p+new Vector2(-12,-9),p+new Vector2(0,-13),p+new Vector2(12,-9),
                    p+new Vector2(9,5),p+new Vector2(0,14),p+new Vector2(-9,5)],ink);
                break;
            case Kind.Damage:
                Line(-9,10,7,-9,6); Line(1,11,11,-2,3); Line(-11,1,-2,-11,3);
                break;
            case Kind.Defeat:
            case Kind.Cancel:
                Line(-9,-9,9,9); Line(-9,9,9,-9);
                break;
            case Kind.Control:
                Line(-6,-10,-6,10,7); Line(6,-10,6,10,7);
                break;
            case Kind.Energy:
                Line(5,-12,-5,1); Line(-7,0,7,0); Line(5,-1,-5,12);
                break;
            case Kind.Draw:
            case Kind.Discard:
                layer.DrawRect(new Rect2(p-new Vector2(10,7), new Vector2(14,18)), ink, false, 3);
                Line(-6,-12,11,-12,3); Line(10,-13,10,6,3);
                break;
            default:
                int sign = kind == Kind.Debuff ? -1 : 1;
                for (int y = -10; y <= 0; y += 10)
                {
                    Line(-11,sign*(y+8),1,sign*y);
                    Line(-1,sign*y,11,sign*(y+8));
                }
                break;
        }
    }

    private void DrawStrike(Vector2 from, Vector2 to, float t, float scale)
    {
        var distance = from.DistanceTo(to);
        if (distance < 4 || t <= 0) return;
        float head = BattleFeedbackProfile.Sample(Profile.strike_curve, t/.53f, Mathf.SmoothStep(0,.53f,t)) * (distance + 45*scale);
        float tail = Mathf.SmoothStep(.23f,1,t) * distance;
        float thick = scale * (1 - Mathf.SmoothStep(.55f,1,t));
        if (head-tail < 4 || thick < .05f) return;
        DrawSetTransform(from,(to-from).Angle());
        void Stroke(float y, float w, Color c)
        {
            var mid = Mathf.Lerp(tail,head,.72f);
            DrawColoredPolygon([new(tail,y),new(mid,y-w),new(head,y),new(mid,y+w)],c);
        }
        Stroke(0,14*thick,Ink);
        Stroke(0,9*thick,Paper);
        Stroke(0,4*thick,Foe);
        Stroke(-22*thick,2*thick,Paper);
    }

    private void DrawBurst(BattleFeedbackProfile.Style style, float t)
    {
        var kind = style.Burst;
        float alpha = 1 - Mathf.SmoothStep(.26f,1,t);
        if (alpha < .01f) return;
        float spread = BattleFeedbackProfile.Sample(style.SpreadCurve, t, 1 - (1-t)*(1-t)*(1-t));
        var tone = new Color(style.Accent,alpha);
        var paper = new Color(Paper,alpha);
        var ink = new Color(Ink,alpha);
        if (kind is Kind.Shield or Kind.Control)
        {
            // 六边形的分段护壁，接触点先亮起，再向外扩散。
            float radius = 54 + spread * 49;
            for (int i = 0; i < 6; i++)
            {
                float angle = Mathf.Pi / 3 * i - Mathf.Pi / 2;
                var a = Vector2.Right.Rotated(angle) * radius;
                var b = Vector2.Right.Rotated(angle + Mathf.Pi/3) * radius;
                DrawLine(a,b,ink,9*alpha,true);
                DrawLine(a,b,tone,5*alpha,true);
                DrawLine(a*.84f, a.Lerp(b,.66f)*.84f,paper,2*alpha,true);
            }
            return;
        }
        if (kind is Kind.Draw or Kind.Discard)
        {
            for (int i = -1; i <= 1; i += 2)
            {
                float x = i * (42 + (kind == Kind.Draw ? 1-spread : spread)*105);
                DrawRect(new Rect2(x-12,-40,25,33),ink);
                DrawRect(new Rect2(x-12,-40,25,33),tone,false,3);
                DrawLine(new(x-26,-19),new(x+23,-27),paper,3,true);
            }
            return;
        }
        if (kind is Kind.Heal or Kind.Buff or Kind.Debuff or Kind.Deploy or Kind.Energy or Kind.Revive or Kind.Summon)
        {
            int direction = kind == Kind.Debuff ? 1 : -1;
            for (int i = 0; i < 7; i++)
            {
                var p = new Vector2((i-3)*32, direction*(spread*92 - (i*37%104) + 24));
                var height = 9 + i*13%21;
                DrawLine(p,p+Vector2.Down*height*-direction,tone,3,true);
                var arm = Vector2.Right*(i%2 == 0 ? 7 : 4);
                DrawLine(p-arm,p+arm,paper,4,true);
                if (kind != Kind.Debuff) DrawLine(p-arm.Orthogonal(),p+arm.Orthogonal(),paper,4,true);
            }
            return;
        }
        if (kind is Kind.Cancel or Kind.Defeat)
        {
            for (int i = -1; i <= 1; i += 2)
            {
                var tip = new Vector2(125, 85*i) * (.5f + spread*.5f);
                var side = new Vector2(5, -8*i) * alpha;
                DrawColoredPolygon([-tip,side*2,tip,-side*2],ink);
                DrawColoredPolygon([-tip,side,tip,-side],tone);
                DrawLine(tip*.65f,tip*.9f,paper,3*alpha,true);
            }
            return;
        }
        for (int i = 0; i < 12; i++)
        {
            var dir = Vector2.Right.Rotated(i * Mathf.Tau/12 - .5f);
            float distance = 35 + spread * (i%3==0 ? 136 : 79 + i*13%31);
            var tip = dir * distance;
            var tail = tip - dir * ((1-t)*distance*.7f);
            var side = dir.Orthogonal() * (i%3 == 0 ? 9 : 4);
            DrawColoredPolygon([tip,tail-side,tail+side], i%2 == 0 ? tone : paper);
        }
    }
}
