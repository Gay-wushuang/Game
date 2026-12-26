using Godot;

// Presentation used only by the peripheral pages; it does not alter the project theme.
internal static class PeripheralLayout
{
    internal static VBoxContainer Build(Control root, string title, string subtitle, System.Action? onBack = null)
    {
        var bg = new ColorRect { Color = new Color(.035f, .04f, .065f), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(bg); bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var margin = new MarginContainer(); root.AddChild(margin); margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 72);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 48);
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 24); margin.AddChild(column);
        var top = new HBoxContainer(); top.AddThemeConstantOverride("separation", 32); column.AddChild(top);
        var back = Button("BackButton", "‹  返回", onBack ?? (() => SceneRouter.Instance.Back()));
        back.CustomMinimumSize = new Vector2(150, 58);
        top.AddChild(back);
        var heading = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; top.AddChild(heading);
        heading.AddChild(Label(title, 36, new Color(.94f, .92f, .93f)));
        heading.AddChild(Label(subtitle, 18, new Color(.65f, .65f, .70f)));
        var rule = new ColorRect { Color = new Color(.65f, .22f, .29f), CustomMinimumSize = new Vector2(0, 2), MouseFilter = Control.MouseFilterEnum.Ignore }; column.AddChild(rule);
        return column;
    }
    internal static PanelContainer Panel(Container parent)
    {
        var panel = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Box(new Color(.075f, .08f, .11f), new Color(.25f, .24f, .28f)));
        parent.AddChild(panel); return panel;
    }
    internal static Label Label(string text, int size, Color color)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", size); label.AddThemeColorOverride("font_color", color); return label;
    }
    internal static StyleBoxFlat Box(Color color, Color border) => new() { BgColor = color, BorderColor = border, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1, ContentMarginLeft = 32, ContentMarginRight = 32, ContentMarginTop = 28, ContentMarginBottom = 28 };
    internal static Button Button(string name, string text, System.Action? action = null)
    {
        var button = new Button
        {
            Name = name, Text = text, CustomMinimumSize = new Vector2(0, 56),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        StyleButton(button);
        if (action != null) button.Pressed += action;
        return button;
    }

    internal static void StyleButton(Button button)
    {
        button.AddThemeFontSizeOverride("font_size", 22);
        button.AddThemeStyleboxOverride("normal", ButtonBox(new Color(.14f, .14f, .18f), new Color(.42f, .39f, .43f)));
        button.AddThemeStyleboxOverride("hover", ButtonBox(new Color(.26f, .18f, .22f), new Color(.75f, .31f, .38f)));
        button.AddThemeStyleboxOverride("pressed", ButtonBox(new Color(.40f, .17f, .23f), new Color(.8f, .36f, .42f)));
        button.AddThemeStyleboxOverride("disabled", ButtonBox(new Color(.09f, .10f, .13f), new Color(.27f, .28f, .30f)));
    }

    private static StyleBoxFlat ButtonBox(Color background, Color border)
    {
        var box = Box(background, border);
        box.ContentMarginLeft = box.ContentMarginRight = 22;
        box.ContentMarginTop = box.ContentMarginBottom = 12;
        return box;
    }
    internal static void Empty(Control root, string title, string subtitle, string message)
    {
        var column = Build(root, title, subtitle); var panel = Panel(column);
        var center = new CenterContainer(); panel.AddChild(center);
        var content = new VBoxContainer(); content.AddThemeConstantOverride("separation", 16); center.AddChild(content);
        var heading = Label("暂无可用内容", 30, new Color(.9f, .88f, .9f)); heading.HorizontalAlignment = HorizontalAlignment.Center; content.AddChild(heading);
        var detail = Label(message, 21, new Color(.64f, .64f, .69f)); detail.HorizontalAlignment = HorizontalAlignment.Center; content.AddChild(detail);
    }
}
