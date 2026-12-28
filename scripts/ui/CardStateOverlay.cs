using Godot;

// Presentation only: does not change whether a card can be played.
public partial class CardStateOverlay : Control
{
    private bool _hovered;
    private bool _selected;
    private bool _disabled;
    private bool _focused;
    public bool IsHovered => _hovered;
    public bool IsSelected => _selected;
    public bool IsDisabled => _disabled;

    public void SetState(bool hovered, bool selected, bool disabled)
    {
        if (_hovered == hovered && _selected == selected && _disabled == disabled) return;
        _hovered = hovered;
        _selected = selected;
        _disabled = disabled;
        QueueRedraw();
    }

    internal void SetKeyboardFocus(bool focused)
    {
        if (_focused == focused) return;
        _focused = focused;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Size.X < 32 || Size.Y < 32) return;
        var bounds = new Rect2(Vector2.Zero, Size);
        var ink = AcademyStyle.Ink;
        if (_disabled)
        {
            DrawRect(bounds, new Color(ink, .58f));
            return;
        }
        if (!_selected && !_hovered && !_focused) return;
        var gold = AcademyStyle.Gold;
        // 收一层墨线，白色插画和深色卡框上的状态边缘都能读清。
        var weight = _selected ? 4 : 2;
        DrawRect(bounds.Grow(-3), ink, false, weight + 2);
        DrawRect(bounds.Grow(-3), _selected ? gold : AcademyStyle.Paper, false, weight);
        if (_focused)
        {
            // 金色角标沿着纸边走，给费用和下方星标让位。
            foreach (var corner in new[] { Vector2.Zero, new Vector2(Size.X, 0), new Vector2(0, Size.Y), Size })
            {
                var dx = corner.X == 0 ? 1 : -1;
                var dy = corner.Y == 0 ? 1 : -1;
                var start = corner + new Vector2(3 * dx, 3 * dy);
                DrawPolyline([start + new Vector2(dx * 21, 0), start, start + new Vector2(0, dy * 21)], gold, 6);
            }
        }
        if (!_selected) return;
        var edge = new Vector2(Size.X - 1, Mathf.Round(Size.Y * .63f));
        DrawColoredPolygon([edge + new Vector2(-29,-2), edge, edge + new Vector2(0,26),
            edge + new Vector2(-35,26)], ink);
        DrawColoredPolygon([edge + new Vector2(-27,1), edge, edge + new Vector2(0,23),
            edge + new Vector2(-31,23)], gold);
        DrawPolyline([edge + new Vector2(-23,12), edge + new Vector2(-17,18),
            edge + new Vector2(-6,6)], ink, 4, true);
    }
}
