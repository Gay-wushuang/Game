using Godot;
using static AcademyStyle;

// 备战与招募共用图鉴。宽屏两行展示全部候选，窄屏由外层网格换行。
internal static class HeroRosterCard
{
    internal const float MinimumWidth = 186;

    internal static Label Populate(Button tile, HeroCardInstance hero)
    {
        var data = hero.Definition;
        var unit = hero.State;
        var (icon, tint) = data.hero_type switch
        {
            HeroDefinition.HeroType.Vanguard => ("vanguard", new Color("bcd0e2")),
            HeroDefinition.HeroType.Assassin => ("assassin", new Color("edc0a6")),
            HeroDefinition.HeroType.Scout => ("scout", new Color("94cdbd")),
            _ => ("priest", new Color("c0b3df"))
        };
        tile.CustomMinimumSize = new Vector2(0, 184);
        tile.SizeFlagsHorizontal = tile.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        tile.AccessibilityName = $"{data.display_name} {data.TypeName()} 生命 {unit.MaxHp} 攻击 {unit.Attack}";
        var body = new VBoxContainer { MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled };
        tile.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = 16;
        body.OffsetTop = 9;
        body.OffsetBottom = -13;
        body.OffsetRight = -18;
        body.AddThemeConstantOverride("separation", 5);
        var art = data.battle_portrait ?? data.idle_artwork ?? data.artwork;
        var matte = new Control
        {
            Name = "RosterPortrait", TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        body.AddChild(matte);
        // 全身原画按眼位对齐，只截取卡面可见区域，保持宽高比。
        matte.Draw += () =>
        {
            var w = matte.Size.X;
            var h = matte.Size.Y;
            if (w < 60 || h < 60) return;
            var frame = new Rect2(Vector2.Zero, matte.Size);
            matte.DrawRect(frame, tint);
            matte.DrawColoredPolygon([new(0,h*.61f),new(w,h*.19f),new(w,h*.3f),new(0,h*.72f)],new Color(Paper,.26f));
            matte.DrawColoredPolygon([new(0,h*.8f),new(w,h*.39f),new(w,h),new(0,h)],new Color(Ink,.12f));
            if (art == null) return;
            // 眼睛尽量居中，同时保留画布两侧的披风、扇骨与盾缘。
            var scale = Mathf.Min(h * 2.35f * data.portrait_zoom / art.GetHeight(), (w - 2) / art.GetWidth());
            var size = art.GetSize() * scale;
            var start = new Vector2(Mathf.Clamp(w * .5f - size.X * data.portrait_center_x, 0, w - size.X),
                data.portrait_bleed_top ? 0 : Mathf.Min(0, h * .37f - size.Y * data.portrait_eye_y)).Round();
            var visible = frame.Intersection(new Rect2(start, size));
            matte.DrawTextureRectRegion(art, visible, new Rect2((visible.Position - start) / scale, visible.Size / scale));
        };
        var heading = new HBoxContainer();
        body.AddChild(heading);
        var name = PeripheralLayout.Label(data.display_name, 27, Paper);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(name);
        var state = PeripheralLayout.Label("", 19, Mint);
        state.Name = "TeamStatus";
        state.AutowrapMode = TextServer.AutowrapMode.Off;
        state.VerticalAlignment = VerticalAlignment.Center;
        heading.AddChild(state);
        var stats = new HBoxContainer();
        stats.AddThemeConstantOverride("separation", 6);
        body.AddChild(stats);
        void Stat(string glyph, string title, Color color)
        {
            stats.AddChild(AcademyArt.Emblem(glyph, 24));
            var label = PeripheralLayout.Label(title, 20, color);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            stats.AddChild(label);
        }
        Stat(icon, data.TypeName(), Gold);
        Stat("heart", unit.MaxHp.ToString(), Paper);
        Stat("attack", unit.Attack.ToString(), Paper);
        tile.Resized += () =>
        {
            var compact = tile.Size.X < 244;
            body.OffsetLeft = compact ? 12 : 16;
            body.OffsetRight = compact ? -12 : -18;
            name.AddThemeFontSizeOverride("font_size", compact ? 21 : 27);
            state.AddThemeFontSizeOverride("font_size", compact ? 16 : 19);
            stats.AddThemeConstantOverride("separation", compact ? 4 : 6);
            foreach (var child in stats.GetChildren())
            {
                if (child is Label label) label.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
                if (child is TextureRect glyph) glyph.CustomMinimumSize = Vector2.One * (compact ? 18 : 24);
            }
        };
        return state;
    }

    internal static void SetSelected(Button tile, Label state, bool selected)
    {
        tile.SetPressedNoSignal(selected);
        state.Text = selected ? "已出战" : "候补";
        state.AddThemeColorOverride("font_color", selected ? Mint : Muted);
        tile.TooltipText = selected ? "点击撤下，右键查看详情" : "点击出战，右键查看详情";
    }
}
