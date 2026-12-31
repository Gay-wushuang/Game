using Godot;
using System.Collections.Generic;
using static BattleDecoration;

/// <summary>分镜中的短对白。只跟随说话人，不接管任何战斗输入或结算。</summary>
public partial class CombatSpeech : Control
{
    private const int VisibleLimit = 2;
    private sealed class Line(UnitSlot slot, string text, bool urgent, bool tutorial)
    {
        public readonly UnitSlot Slot = slot;
        public readonly UnitState? Speaker = slot.Unit;
        public readonly TextureRect? Portrait = slot.GetNodeOrNull<TextureRect>("%CharacterSprite");
        public readonly string Text = text;
        public readonly bool Urgent = urgent;
        public readonly bool Tutorial = tutorial;
        public readonly float Duration = Mathf.Clamp(1.95f + text.Length * .085f, 2.45f, 4.2f);
        public float Age;
        public int MaxWidth;
        public int FontSize;
        public string[] Rows = [];
        public Vector2 Box;
    }

    private readonly List<Line> _lines = [];
    private Font _font = null!;
    public int ActiveCount => _lines.Count;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        FocusMode = FocusModeEnum.None;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _font = new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = .65f };
        SetProcess(false);
    }

    public void Say(UnitSlot slot, string text, bool urgent = false, bool tutorial = false)
    {
        if (!IsInstanceValid(slot) || slot.Unit == null || string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim().Replace("\r", "");
        var old = _lines.Find(line => line.Slot == slot);
        if (old != null)
        {
            if (old.Speaker == slot.Unit && (old.Text == text || (old.Urgent && !urgent))) return;
            _lines.Remove(old);
        }
        if (_lines.Count >= VisibleLimit)
        {
            // 先让最新的关键对白出现。剧情日志和画格在调用方独立记录。
            int previous = _lines.FindIndex(line => !line.Urgent);
            if (previous < 0 && !urgent) return;
            _lines.RemoveAt(previous < 0 ? 0 : previous);
        }
        _lines.Add(new Line(slot, text, urgent, tutorial));
        SetProcess(true);
        QueueRedraw();
    }

    public void ClearTutorial()
    {
        if (_lines.RemoveAll(line => line.Tutorial) == 0) return;
        if (_lines.Count == 0) SetProcess(false);
        QueueRedraw();
    }

    public void Clear()
    {
        _lines.Clear();
        SetProcess(false);
        QueueRedraw();
    }

    public override void _ExitTree() => Clear();

    public override void _Process(double delta)
    {
        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            var line = _lines[i];
            line.Age += (float)delta;
            if (line.Age >= line.Duration || !IsInstanceValid(line.Slot)
                || !line.Slot.IsInsideTree() || line.Slot.Unit != line.Speaker)
                _lines.RemoveAt(i);
        }
        if (_lines.Count == 0) SetProcess(false);
        QueueRedraw();
    }

    private float Width(string text, int size) => _font.GetStringSize(text, fontSize: size).X;

    // 优先在标点后换行。按实际字体宽度适配窄格，避免把句末标点单独留在第二行。
    private void Fit(Line line, int available)
    {
        if (line.MaxWidth == available) return;
        line.MaxWidth = available;
        int width = available - 46;
        const string stops = "，。！？、：…」”";
        string text = line.Text.Replace("\n", "");
        int forced = line.Text.IndexOf('\n');
        for (int size = 26; size >= 18; size -= 2)
        {
            line.FontSize = size;
            if (forced < 0 && Width(text, size) <= width)
            {
                line.Rows = [text];
                break;
            }
            int best = -1;
            float score = float.MaxValue;
            for (int i = 1; i < text.Length; i++)
            {
                if (char.IsLowSurrogate(text[i]) || stops.Contains(text[i])) continue;
                float left = Width(text[..i], size), right = Width(text[i..], size);
                if (Mathf.Max(left, right) > width) continue;
                float cost = Mathf.Abs(left - right) - (stops.Contains(text[i-1]) ? size * 3 : 0)
                    - (i == forced ? width * 2 : 0);
                if (cost < score) { best = i; score = cost; }
            }
            if (best > 0)
            {
                line.Rows = [text[..best], text[best..]];
                break;
            }
            if (size == 18)
            {
                int length = Mathf.Min(text.Length, width / size * 2 - 1);
                text = text[..length] + "…";
                line.Rows = [text[..(length / 2)], text[(length / 2)..]];
            }
        }
        float widest = 0;
        foreach (string row in line.Rows) widest = Mathf.Max(widest, Width(row, line.FontSize));
        line.Box = new Vector2(Mathf.Clamp(widest + 46, 98, available),
            line.Rows.Length * (line.FontSize + 6) + 24).Round();
    }

    public override void _Draw()
    {
        if (Size.X < 1 || Size.Y < 1) return;
        var toLayer = GetGlobalTransform().AffineInverse();
        foreach (var line in _lines)
        {
            var slot = line.Slot;
            if (!IsInstanceValid(slot) || slot.Unit != line.Speaker || !slot.IsVisibleInTree()
                || slot.Size.X < 200 || slot.PlacementHero != null) continue;
            bool enemy = slot.Side == "enemy";
            var panel = new Rect2(toLayer * slot.GlobalPosition, slot.Size);
            var eye = panel.Position + panel.Size * new Vector2(.5f, enemy ? .33f : .25f);
            // 与 UnitSlot.LayoutPortrait 一致。根据实际立绘取眼线，换位、翻转和收格时仍指向本人。
            if (line.Portrait is { } art && IsInstanceValid(art) && line.Speaker?.Definition is HeroDefinition hero
                && art.Texture != null && art.Texture == hero.battle_portrait)
            {
                float x = art.FlipH ? 1 - hero.portrait_center_x : hero.portrait_center_x;
                eye = toLayer * (art.GetGlobalTransform() * (art.Size * new Vector2(x, hero.portrait_eye_y)));
            }
            float left = Mathf.Max(panel.Position.X + 30, enemy ? 224 : 22);
            float right = Mathf.Min(panel.End.X - 30, Size.X - 22);
            if (right - left < 150) continue;
            // 三人同屏时用两行短句留出眼睛和武器的位置，始终让尖角落在脸侧。
            int side = eye.X - left > right - eye.X ? -1 : 1;
            if (panel.Size.X >= Size.X * .44f)
                side = panel.GetCenter().X > Size.X * .5f ? 1 : -1;
            float room = side < 0 ? eye.X - left : right - eye.X;
            bool beside = room >= 250;
            float gap = Mathf.Clamp(room * .36f, 96, 136);
            Fit(line, Mathf.FloorToInt(Mathf.Min(310, beside ? room - gap : right - left)));
            float x0 = beside ? eye.X + side * (gap + line.Box.X * .5f) : eye.X;
            x0 = Mathf.Clamp(x0, left + line.Box.X * .5f, right - line.Box.X * .5f);
            float top = enemy ? 79 : panel.Position.Y + Rise(panel.Size.Y) * (1 - 2 * x0 / Size.X) + 24;
            float y0 = beside ? eye.Y - 24 : top + line.Box.Y * .5f;
            y0 = Mathf.Clamp(y0, top + line.Box.Y * .5f, panel.Position.Y + panel.Size.Y * .51f - line.Box.Y * .5f);
            float alpha = Mathf.Clamp(Mathf.Min(.3f + line.Age * 7, (line.Duration - line.Age) * 4), 0, 1);
            DrawBubble(line, new Vector2(x0, y0).Round(), beside ? -side : 0, alpha);
        }
    }

    private void DrawBubble(Line line, Vector2 center, int direction, float alpha)
    {
        var half = line.Box * .5f;
        float radius = Mathf.Min(half.Y, 26);
        var edge = new List<Vector2>(37);
        for (int i = 0; i < 4; i++)
        {
            var corner = center + new Vector2(i == 0 || i == 3 ? 1 : -1, i < 2 ? 1 : -1) * (half - Vector2.One * radius);
            for (int j = 0; j <= 7; j++)
                edge.Add(corner + Vector2.FromAngle((i + j / 7f) * Mathf.Pi * .5f) * radius);
            if (i == 0)
            {
                float root = direction * Mathf.Max(0, half.X - radius - 15);
                var point = center + new Vector2(root, half.Y);
                edge.Add(point + Vector2.Right * 11);
                edge.Add(point + new Vector2(direction * 48, direction == 0 ? 18 : 24));
                edge.Add(point - Vector2.Right * 11);
            }
        }
        var shade = new Vector2[edge.Count];
        for (int i = 0; i < edge.Count; i++) shade[i] = edge[i] + new Vector2(4, 6);
        var ink = new Color(Ink, alpha);
        DrawColoredPolygon(shade, new Color(Ink, alpha * .44f));
        DrawColoredPolygon(edge.ToArray(), new Color(Paper, alpha));
        edge.Add(edge[0]);
        DrawPolyline(edge.ToArray(), ink, line.Urgent ? 5 : 3, true);
        int fontSize = line.FontSize;
        float y = center.Y - line.Rows.Length * (fontSize + 6) * .5f + 3
            + _font.GetAscent(fontSize) + (fontSize - _font.GetHeight(fontSize)) * .5f;
        foreach (string row in line.Rows)
        {
            DrawString(_font, new Vector2(center.X - Width(row, fontSize) * .5f, y).Round(),
                row, HorizontalAlignment.Left, -1, fontSize, ink);
            y += fontSize + 6;
        }
    }
}
