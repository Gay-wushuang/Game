using Godot;

// Presentation used only by the peripheral pages; it does not alter the project theme.
internal static class PeripheralLayout
{
    internal static VBoxContainer Build(Control root, string title, string subtitle, string icon,
        string background = "academy", System.Action? onBack = null)
    {
        var bg = AcademyArt.Background(background);
        bg.SelfModulate = new Color(.45f, .49f, .60f);
        root.AddChild(bg);
        var margin = new MarginContainer(); root.AddChild(margin); margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 72);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 48);
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 24); margin.AddChild(column);
        var top = new HBoxContainer(); top.AddThemeConstantOverride("separation", 32); column.AddChild(top);
        var back = root.GetNodeOrNull<Button>("BackButton") ?? new Button { Name = "BackButton" };
        if (back.GetParent() == null) top.AddChild(back);
        else back.Reparent(top, false);
        back.Text = "返回";
        back.FocusMode = Control.FocusModeEnum.All;
        back.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        back.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        back.CustomMinimumSize = new Vector2(150, 58);
        StyleButton(back);
        back.Show();
        back.Pressed += onBack ?? (() => SceneRouter.Instance.Back());
        top.AddChild(AcademyArt.Emblem(icon));
        var heading = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; top.AddChild(heading);
        heading.AddChild(Label(title, 36, new Color(.94f, .92f, .93f)));
        heading.AddChild(Label(subtitle, 19, new Color(.80f, .85f, .94f)));
        return column;
    }
    internal static PanelContainer Panel(Container parent, string frame = "panel_outer")
    {
        var panel = new PanelContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        };
        panel.AddThemeStyleboxOverride("panel", AcademyArt.Box(frame));
        parent.AddChild(panel); return panel;
    }
    internal static Label Label(string text, int size, Color color)
    {
        var label = new Label
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color(.01f, .025f, .06f, .9f));
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        return label;
    }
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
        button.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        if (button is not OptionButton) button.ThemeTypeVariation = "DenseButton";
        button.AddThemeFontSizeOverride("font_size", 22);
        button.AddThemeColorOverride("font_color", new Color(.95f, .96f, 1));
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", new Color(1, .89f, .58f));
        button.AddThemeColorOverride("font_disabled_color", new Color(.65f, .70f, .79f));
        foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
            button.AddThemeStyleboxOverride(state, AcademyArt.Box($"button_{state}"));
        button.AddThemeStyleboxOverride("hover_pressed", button.GetThemeStylebox("pressed"));
        if (button is OptionButton options)
        {
            var popup = options.GetPopup();
            popup.AddThemeStyleboxOverride("panel", AcademyArt.Box("panel_inner"));
            popup.AddThemeStyleboxOverride("hover", AcademyArt.Box("button_hover"));
            popup.AddThemeConstantOverride("v_separation", 14);
        }
    }

    internal static void StyleInput(LineEdit input)
    {
        input.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        input.AddThemeStyleboxOverride("normal", AcademyArt.Box("button_normal"));
        var focus = AcademyArt.Box("button_hover");
        focus.DrawCenter = false;
        input.AddThemeStyleboxOverride("focus", focus);
    }

    internal static void StyleDialog(ConfirmationDialog dialog)
    {
        dialog.AddThemeStyleboxOverride("panel", AcademyArt.Box("panel_outer"));
        StyleButton(dialog.GetOkButton());
        StyleButton(dialog.GetCancelButton());
    }
}
