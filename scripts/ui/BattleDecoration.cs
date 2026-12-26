using Godot;

public partial class BattleDecoration : Control
{
    private readonly Texture2D _divider = GD.Load<Texture2D>("res://assets/art/ui/academy/divider.png");
    private readonly Texture2D _compass = AcademyArt.Icon("compass");

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        var center = (Size / 2).Round();
        var span = center.X - 64;
        if (span <= 0) return;
        var tint = new Color(1, 1, 1, .76f);
        DrawTextureRect(_divider, new Rect2(28, center.Y - 6, span, 12), false, tint);
        DrawTextureRect(_divider, new Rect2(center.X + 36, center.Y - 6, span, 12), false, tint);
        DrawTexture(_compass, center - new Vector2(32, 32));
    }
}
