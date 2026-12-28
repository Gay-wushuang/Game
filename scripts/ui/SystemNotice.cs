using Godot;

public partial class SystemNotice : Control
{
    public static SystemNotice Instance { get; private set; } = null!;
    private Label _message = null!;
    private Control _panel = null!;
    private CanvasLayer _layer = null!;
    private Tween? _entrance;

    public override void _Ready()
    {
        Instance = this;
        _message = GetNode<Label>("%Message");
        _panel = GetNode<Control>("%Panel");
        _panel.AddThemeStyleboxOverride("panel", AcademyStyle.Panel());
        _message.AddThemeColorOverride("font_color", AcademyStyle.Paper);
        GetNode<TextureRect>("%Icon").Texture = AcademyArt.Icon("spark");
        _layer = GetNode<CanvasLayer>("CanvasLayer");
        _layer.Visible = false;
        GetNode<Button>("%Backdrop").Pressed += Hide;
    }

    public void Show(string text = "敬请期待")
    {
        _message.Text = text;
        _layer.Visible = true;
        _entrance?.Kill();
        _panel.Modulate = new Color(Colors.White, 0);
        _entrance = CreateTween();
        _entrance.TweenProperty(_panel, "modulate:a", 1f, .12);
    }

    public new void Hide()
    {
        _layer.Visible = false;
    }

    public override void _Input(InputEvent input)
    {
        if (!_layer.Visible) return;
        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) { Hide(); GetViewport().SetInputAsHandled(); }
    }
}
