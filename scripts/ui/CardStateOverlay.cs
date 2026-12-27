using Godot;

// Presentation only: does not change whether a card can be played.
public partial class CardStateOverlay : Control
{
    private bool _hovered;
    private bool _selected;
    private bool _disabled;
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

    public override void _Draw()
    {
        var bounds = new Rect2(Vector2.Zero, Size);
        if (_disabled)
        {
            DrawRect(bounds, new Color(AcademyStyle.Ink, .58f));
            return;
        }
        if (!_selected && !_hovered) return;
        // One selection language for poster and fallback cards. Use the right
        // edge for the check so AP, card name and rarity remain unobstructed.
        var accent = _selected ? AcademyStyle.Gold : AcademyStyle.Paper;
        DrawRect(bounds.Grow(-2), accent, false, _selected ? 4 : 2);
        if (!_selected) return;
        var edge = new Vector2(Size.X, Size.Y * .63f);
        DrawColoredPolygon([edge + new Vector2(-26,0), edge, edge + new Vector2(0,24),
            edge + new Vector2(-31,24)], AcademyStyle.Ink);
        DrawPolyline([edge + new Vector2(-22,12), edge + new Vector2(-17,17),
            edge + new Vector2(-7,6)], accent, 4, true);
    }
}
