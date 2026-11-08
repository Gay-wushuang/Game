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
            DrawRect(bounds, new Color(.04f, .07f, .1f, .58f));
            DrawRect(bounds.Grow(-2), new Color(.46f, .58f, .68f), false, 2);
        }
        else if (_selected)
            DrawRect(bounds.Grow(-2), new Color(.94f, .32f, .41f), false, 3);
        else if (_hovered)
            DrawRect(bounds.Grow(-2), new Color(.68f, .79f, .87f), false, 2);
    }
}
