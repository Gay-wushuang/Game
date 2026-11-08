using Godot;

public partial class BattleDecoration : Control
{
    public override void _Ready() { MouseFilter = MouseFilterEnum.Ignore; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); Resized += QueueRedraw; }
    public override void _Draw()
    {
        var red = new Color(.54f, .22f, .31f, .22f);
        var faint = new Color(.42f, .48f, .57f, .07f);
        var center = Size / 2;
        DrawLine(new Vector2(28, center.Y), new Vector2(Size.X - 28, center.Y), red, 1);
        DrawArc(center, Size.X * .37f, 0, Mathf.Tau, 100, faint, 1);
        DrawArc(center, Size.X * .43f, 0, Mathf.Tau, 100, faint, 1);
        DrawCircle(center, 27, new Color(.07f, .06f, .10f));
        DrawArc(center, 27, 0, Mathf.Tau, 48, red, 2);
        DrawColoredPolygon(new[] { center + new Vector2(0, -10), center + new Vector2(6, 0), center + new Vector2(0, 10), center + new Vector2(-6, 0) }, new Color(.56f, .25f, .34f, .7f));
        for (var i = 0; i < 9; i++) DrawLine(new Vector2(Size.X * i / 8, Size.Y), center, faint, 1);
    }
}
