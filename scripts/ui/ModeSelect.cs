using Godot;

public partial class ModeSelect : Control
{
    public override void _Ready()
    {
        GetNode<Control>("Bg").Visible = false;
        GetNode<Control>("PlayerBar").Visible = false;
        var background = new ColorRect { Color = new Color(.035f, .04f, .055f), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(background); MoveChild(background, 0); background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(margin); margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 60);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 48);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 20); margin.AddChild(column);

        var back = GetNode<Button>("%BackButton"); Reparent(back, column); back.Text = "‹  返回"; back.CustomMinimumSize = new Vector2(150, 55); back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin; Style(back, false); back.Pressed += () => SceneRouter.Instance.Back();
        column.AddChild(Label("选择模式", 38, new Color(.94f, .93f, .95f)));
        column.AddChild(Label("选择一个模式开始旅程", 19, new Color(.62f, .65f, .7f)));
        var cards = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        cards.AddThemeConstantOverride("separation", 18); column.AddChild(cards);
        Mode(cards, "%StoryButton", "01", "故事模式", "进入关卡选择", true, () => SceneRouter.Instance.GoTo(SceneRouter.Scenes.LevelSelect));
        Mode(cards, "%ChallengeButton", "02", "挑战模式", "敬请期待", false, () => SystemNotice.Instance.Show("敬请期待"));
        Mode(cards, "%ArenaButton", "03", "竞技场", "敬请期待", false, () => SystemNotice.Instance.Show("敬请期待"));
        Mode(cards, "%PvpButton", "04", "PVP 模式", "敬请期待", false, () => SystemNotice.Instance.Show("敬请期待"));
    }

    private void Mode(Container parent, string path, string number, string title, string status, bool available, System.Action action)
    {
        var button = GetNode<Button>(path); Reparent(button, parent);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill; button.SizeFlagsVertical = SizeFlags.ExpandFill;
        button.Text = ""; Style(button, available); button.Pressed += action;
        var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        button.AddChild(inset); inset.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) inset.AddThemeConstantOverride(side, 24);
        var content = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore }; inset.AddChild(content);
        content.AddChild(Label(number, 21, available ? new Color(.84f, .32f, .38f) : new Color(.43f, .45f, .49f)));
        var spacer = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore }; content.AddChild(spacer);
        content.AddChild(Label(title, 28, available ? Colors.White : new Color(.6f, .62f, .66f)));
        content.AddChild(Label(status, 18, available ? new Color(.85f, .5f, .54f) : new Color(.45f, .47f, .51f)));
    }

    private static Label Label(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size); label.AddThemeColorOverride("font_color", color); return label;
    }
    private static void Reparent(Control control, Node parent) { control.GetParent().RemoveChild(control); parent.AddChild(control); }
    private static void Style(Button button, bool primary)
    {
        foreach (var state in new[] { "normal", "hover", "pressed" })
        {
            var hover = state != "normal";
            var box = new StyleBoxFlat { BgColor = hover ? new Color(.14f, .13f, .16f) : new Color(.075f, .08f, .10f), BorderColor = primary ? new Color(.7f, .2f, .27f) : new Color(.3f, .31f, .35f), BorderWidthTop = primary ? 4 : 1, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthBottom = 1, ContentMarginLeft = 18, ContentMarginRight = 18 };
            button.AddThemeStyleboxOverride(state, box);
        }
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
    }
}
