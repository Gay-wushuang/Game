using Godot;

// Presentation only: does not change whether a card can be played.
public partial class CardStateOverlay : Control
{
    private readonly StyleBoxTexture _edge = new()
    {
        Texture = GD.Load<Texture2D>("res://assets/art/ui/academy/button_hover.png"),
        DrawCenter = false,
        TextureMarginLeft = 13, TextureMarginRight = 13, TextureMarginTop = 8, TextureMarginBottom = 8
    };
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
            return;
        }
        if (!_selected && !_hovered) return;
        _edge.ModulateColor = _selected ? new Color(1.8f, 1.35f, .48f) : Colors.White;
        DrawStyleBox(_edge, bounds);
        if (_selected)
            DrawTextureRect(AcademyArt.Icon("merit"), new Rect2(6, 153, 38, 38), false);
    }
}
