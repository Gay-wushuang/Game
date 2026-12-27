using Godot;
using static AcademyStyle;

// 备战与招募共用宽幅图鉴。完整画布用于观察武器、披风与牵线，战场另按眼位裁切。
internal static class HeroRosterCard
{
    internal static void Populate(Button tile, HeroCardInstance hero)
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
        tile.CustomMinimumSize = new Vector2(0, 274);
        tile.SizeFlagsHorizontal = tile.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        tile.AccessibilityName = $"{data.display_name} {data.TypeName()} 生命 {unit.MaxHp} 攻击 {unit.Attack}";
        var body = new HBoxContainer { MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled };
        tile.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = 16;
        body.OffsetTop = 6;
        body.OffsetBottom = -9;
        body.OffsetRight = -24;
        body.AddThemeConstantOverride("separation", 24);
        var art = data.battle_portrait ?? data.idle_artwork ?? data.artwork;
        var matte = new Control
        {
            Name = "RosterPortrait", TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        body.AddChild(matte);
        // 横幅图贴底，披风尖端仍在框内。牵线从色纸顶边引入。
        matte.Draw += () =>
        {
            var w = matte.Size.X;
            var h = matte.Size.Y;
            if (w < 60 || h < 60) return;
            matte.DrawColoredPolygon([new(4,0),new(w+12,0),new(w-16,h),new(0,h)],tint);
            matte.DrawColoredPolygon([new(2,h*.61f),new(w+7,h*.19f),new(w+4,h*.3f),new(2,h*.72f)],new Color(Paper,.26f));
            matte.DrawColoredPolygon([new(1,h*.8f),new(w+2,h*.39f),new(w-16,h),new(0,h)],new Color(Ink,.12f));
            matte.DrawLine(new(w+17,0),new(w-11,h),tint,3,true);
            if (art == null) return;
            var size = (art.GetSize() * Mathf.Min(w / art.GetWidth(), h / art.GetHeight())).Round();
            var start = new Vector2((w - size.X) / 2, data.portrait_bleed_top ? 0 : h - size.Y);
            matte.DrawTextureRect(art, new Rect2(start.Round(), size), false);
        };
        var text = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new(156, 0)
        };
        text.AddThemeConstantOverride("separation", 10);
        body.AddChild(text);
        void Line(string glyph, string title, Color color, string? value = null)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 9);
            row.AddChild(AcademyArt.Emblem(glyph, 28));
            var label = PeripheralLayout.Label(title, 20, color);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(label);
            if (value != null)
            {
                var number = PeripheralLayout.Label(value, 22, Paper);
                number.AutowrapMode = TextServer.AutowrapMode.Off;
                row.AddChild(number);
            }
            text.AddChild(row);
        }
        Line(icon, data.TypeName(), Gold);
        text.AddChild(PeripheralLayout.Label(data.display_name, 36, Paper));
        text.AddChild(new ColorRect { Color = new Color(tint, .56f), CustomMinimumSize = new Vector2(0, 2) });
        Line("heart", "生命", Muted, unit.MaxHp.ToString());
        Line("attack", "攻击", Muted, unit.Attack.ToString());
    }
}
