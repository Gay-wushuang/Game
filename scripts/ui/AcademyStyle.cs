using Godot;

// Shared palette and roles for menus, battle controls, cards and dialogs.
internal static class AcademyStyle
{
    internal static readonly Color Ink = new("0c1423"), Paper = new("fff6e5"),
        Mint = new("56ead1"), Coral = new("ff7965"), Gold = new("ffd17c"),
        Muted = new("b4c3d7"), Slate = new("192a40"), Hover = new("264559");
    internal const int HudIcon = 24, DialogIcon = 28, MenuIcon = 48;

    internal static void Icon(Button button, string key, int size)
    {
        button.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        var hud = button.ThemeTypeVariation == "HudButton";
        var glyph = hud ? BattleGlyph.Create(key, size) : null;
        // Also support builds without the SVG loader. These two HUD symbols
        // don't have an equivalent file in the large menu icon set.
        if (key == "close" && glyph == null)
        {
            button.Text = "×";
            button.AccessibilityName = button.TooltipText;
            return;
        }
        button.Icon = glyph ?? AcademyArt.Icon(key == "battle_info" ? "target" : key);
        button.AddThemeConstantOverride("icon_max_width", size);
        button.AddThemeConstantOverride("h_separation", hud ? 6 : size >= MenuIcon ? 22 : 10);
        if (glyph != null)
        {
            var normal = button.GetThemeStylebox("normal") as AcademyButtonFace;
            var accent = normal?.Accent ?? Paper;
            button.AddThemeColorOverride("icon_normal_color", accent);
            button.AddThemeColorOverride("icon_focus_color", accent);
            button.AddThemeColorOverride("icon_hover_color", Gold);
            button.AddThemeColorOverride("icon_pressed_color", Ink);
            button.AddThemeColorOverride("icon_hover_pressed_color", Ink);
        }
        if (size == MenuIcon)
        {
            foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
                if (button.GetThemeStylebox(state) is AcademyButtonFace face)
                {
                    face.MenuIcon = true;
                    face.ContentMarginLeft = 27;
                    face.ContentMarginRight = 36;
                }
        }
        if (button.Text.Length == 0 && button.TooltipText.Length > 0)
        {
            button.IconAlignment = HorizontalAlignment.Center;
            button.AccessibilityName = button.TooltipText;
        }
    }

    internal static void Button(Button button, bool compact = false, bool primary = false,
        bool destructive = false, bool hud = false, Color? accent = null, bool light = false)
    {
        button.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        if (button is not OptionButton) button.ThemeTypeVariation = hud ? "HudButton" : "DenseButton";
        button.AddThemeFontSizeOverride("font_size", hud ? 18 : compact ? 19 : 22);
        var mark = destructive ? Coral : accent ?? (primary ? Paper : Mint);
        var face = primary ? Mint : light ? Paper : hud ? new Color(Ink, .94f) : Slate;
        var text = primary || light ? Ink : destructive ? Coral : Paper;
        // A button containing a view (mode art, campaign, duel units) has separate
        // captions. Preserve their light-on-dark contrast while pressed.
        var tile = button.Text.Length == 0 && !hud && !destructive && button is not OptionButton;
        var down = tile ? new Color("164d52") : destructive ? Coral : primary ? new Color("2bcbb5") : Mint;
        // AcceptDialog resets its action buttons' custom minimum size on layout.
        // Reserve the hit area in the style margins so it survives each popup.
        var side = hud ? (button.Text.Length == 0 ? 9 : 11) : compact ? 34 : 24;
        var vertical = hud ? 5 : compact ? 13 : 10;
        AcademyButtonFace Face(Color fill, Color stripe) => new()
        {
            Fill = fill, Accent = stripe, Primary = primary, Hud = hud,
            ContentMarginLeft = hud ? side + 3 : side, ContentMarginRight = primary && !compact ? 50 : side,
            ContentMarginTop = vertical, ContentMarginBottom = vertical
        };
        var pressed = Face(down, tile ? Mint : Ink);
        pressed.Pressed = true;
        var disabled = Face(new Color("1c283b"), new Color("63778f"));
        disabled.Disabled = true;
        button.AddThemeStyleboxOverride("normal", Face(face, mark));
        button.AddThemeStyleboxOverride("hover", Face(primary ? Paper : Hover, destructive ? Coral : Gold));
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.AddThemeStyleboxOverride("disabled", disabled);
        button.AddThemeStyleboxOverride("focus", new AcademyButtonFace { Focus = true, Hud = hud });
        button.AddThemeColorOverride("font_color", text);
        button.AddThemeColorOverride("font_focus_color", text);
        button.AddThemeColorOverride("font_hover_color", primary ? Ink : Paper);
        button.AddThemeColorOverride("font_pressed_color", tile ? Paper : Ink);
        button.AddThemeColorOverride("font_hover_pressed_color", tile ? Paper : Ink);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        button.AddThemeColorOverride("icon_disabled_color", new Color(Muted, .8f));
    }

    internal static StyleBoxFlat Panel(bool inner = false, int inset = 24)
    {
        var panel = new StyleBoxFlat
        {
            BgColor = new Color(inner ? Slate : Ink, .98f),
            BorderWidthLeft = inner ? 3 : 5,
            BorderColor = inner ? new Color("566d8a") : Mint,
            CornerRadiusTopRight = 12,
            ShadowColor = new Color(Ink, .58f), ShadowOffset = new(4, 5), ShadowSize = 1
        };
        panel.SetContentMarginAll(inset);
        return panel;
    }

    internal static void Dialog(AcceptDialog dialog, bool destructive = false)
    {
        var panel = Panel(inset: 20);
        panel.CornerRadiusTopRight = 0;
        panel.ShadowSize = 0;
        panel.BorderColor = destructive ? Coral : Mint;
        dialog.AddThemeStyleboxOverride("panel", panel);
        dialog.AddThemeConstantOverride("buttons_separation", 14);
        dialog.MinSize = dialog.MinSize.Max(new Vector2I(392, 164));
        var body = dialog.GetLabel();
        body.ThemeTypeVariation = "DialogLabel";
        body.HorizontalAlignment = HorizontalAlignment.Center;
        if (dialog.OkButtonText is "" or "OK") dialog.OkButtonText = "确定";
        if (dialog is ConfirmationDialog confirm && confirm.CancelButtonText is "" or "Cancel")
            confirm.CancelButtonText = "取消";

        var ok = dialog.GetOkButton();
        // Custom content and the internal action row are separate in AcceptDialog.
        // Leave the card tiles, check buttons and other custom controls intact.
        StyleContent(dialog);
        var actions = ok.GetParent();
        for (int index = 0; index < actions.GetChildCount(true); index++)
        {
            if (actions.GetChild(index, true) is not Button button) continue;
            Button(button, compact: true, primary: button == ok && !destructive,
                destructive: button == ok && destructive);
        }
        if (dialog.HasMeta("academy_scrim")) return;
        dialog.SetMeta("academy_scrim", true);
        CanvasLayer? shade = null;
        void RemoveShade()
        {
            if (GodotObject.IsInstanceValid(shade))
            {
                shade!.Visible = false;
                shade.QueueFree();
            }
            shade = null;
        }
        dialog.TreeExiting += RemoveShade;
        dialog.VisibilityChanged += () =>
        {
            RemoveShade();
            if (!dialog.Visible || !dialog.IsInsideTree() || !dialog.IsEmbedded()) return;
            shade = new CanvasLayer { Name = "DialogShade", Layer = 60 };
            dialog.GetParent().AddChild(shade);
            var veil = new ColorRect { Color = new Color(Ink, .52f), MouseFilter = Control.MouseFilterEnum.Ignore };
            shade.AddChild(veil);
            veil.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        };
    }

    private static void StyleContent(Node parent)
    {
        for (int index = 0; index < parent.GetChildCount(); index++)
        {
            var node = parent.GetChild(index);
            if (node is Button button)
            {
                if (button.GetType() == typeof(Button) || button is OptionButton)
                    Button(button, compact: true);
            }
            else if (node is Container) StyleContent(node);
        }
    }
}
