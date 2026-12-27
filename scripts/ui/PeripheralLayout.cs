using Godot;

// Shared page layout. Control styles are also used by the battle HUD and dialogs.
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
        heading.AddChild(Label(title, 36, AcademyStyle.Paper));
        heading.AddChild(Label(subtitle, 19, AcademyStyle.Muted));
        return column;
    }
    internal static PanelContainer Panel(Container parent, string frame = "panel_outer")
    {
        var panel = new PanelContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        };
        panel.AddThemeStyleboxOverride("panel", AcademyStyle.Panel(frame == "panel_inner"));
        parent.AddChild(panel); return panel;
    }
    internal static Label Label(string text, int size, Color color)
    {
        var label = new Label
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.ThemeTypeVariation = size >= 28 ? "SectionLabel" : "BodyLabel";
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color(.01f, .025f, .06f, .9f));
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        return label;
    }
    internal static Button Button(string name, string text, System.Action? action = null,
        bool primary = false, bool destructive = false)
    {
        var button = new Button
        {
            Name = name, Text = text, CustomMinimumSize = new Vector2(0, 56),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        AcademyStyle.Button(button, primary: primary, destructive: destructive);
        if (action != null) button.Pressed += action;
        return button;
    }

    internal static void StyleButton(Button button) => AcademyStyle.Button(button);

    internal static void StyleInput(LineEdit input)
    {
        input.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        input.ThemeTypeVariation = "AcademyInput";
    }

    internal static void StyleDialog(ConfirmationDialog dialog, bool destructive = false) =>
        AcademyStyle.Dialog(dialog, destructive);
}
