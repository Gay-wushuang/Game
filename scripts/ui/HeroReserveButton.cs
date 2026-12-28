using Godot;
using System;

// Both click-to-place and native Godot drag-and-drop start the same selection.
public partial class HeroReserveButton : Button
{
    public HeroCardInstance Hero { get; private set; } = null!;
    private Func<HeroCardInstance, bool> _select = null!;
    private bool _selected;
    public void SetCompact(bool compact) => CustomMinimumSize = new Vector2(85, compact ? 68 : 74);

    public void Setup(HeroCardInstance hero, Func<HeroCardInstance, bool> select)
    {
        Hero = hero;
        _select = select;
        SetCompact(true);
        SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseDefaultCursorShape = CursorShape.Drag;
        FocusMode = FocusModeEnum.None;
        TextureFilter = TextureFilterEnum.Nearest;
        Text = hero.State.Name;
        AccessibilityName = Text;
        ClipText = true;
        var empty = new StyleBoxEmpty();
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, empty);
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_disabled_color" })
            AddThemeColorOverride(color, Colors.Transparent);
        MouseEntered += QueueRedraw;
        MouseExited += QueueRedraw;
        Pressed += () => { if (!Disabled) _select(Hero); };
    }

    public void SetSelected(bool selected)
    {
        if (_selected == selected) return;
        _selected = selected;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Hero == null || Size.X < 16 || Size.Y < 16) return;
        var hero = Hero.Definition;
        var artwork = hero.battle_portrait ?? hero.idle_artwork ?? hero.artwork;
        var hot = !Disabled && (IsHovered() || _selected);
        var edge = hot ? new Color("ffd17c") : Disabled ? new Color("64718b") : BattleDecoration.Ally;
        var ink = BattleDecoration.Ink;
        var w = Size.X;
        var h = Size.Y;
        var slant = h * .1f;
        DrawColoredPolygon([new(slant,0), new(w,0), new(w-slant,h), new(0,h)], hot ? edge : ink);
        Vector2[] face = [new(slant+2,2), new(w-2,2), new(w-slant-2,h-3), new(2,h-3)];
        var bg = hero.hero_type switch
        {
            HeroDefinition.HeroType.Vanguard => new Color("646a87"),
            HeroDefinition.HeroType.Assassin => new Color("873443"),
            HeroDefinition.HeroType.Scout => new Color("2b575c"),
            _ => new Color("664f82")
        };
        DrawColoredPolygon(face, bg);
        if (artwork != null)
        {
            // 纵向全身图在双眼周围截取头像，方形半身像保留原倍率。
            var uv = new Vector2[face.Length];
            float scale = artwork.GetSize().Aspect() <= .6f ? 4.8f : 2.53f;
            var extent = artwork.GetSize() * (h * scale * hero.portrait_zoom / artwork.GetHeight());
            for (int i = 0; i < uv.Length; i++)
                uv[i] = hero.battle_portrait != null
                    ? (face[i] - new Vector2(w * .5f, h * .5f)) / extent + new Vector2(hero.portrait_center_x, hero.portrait_eye_y)
                    : (new Vector2(23,0) + face[i] / Size * new Vector2(82,68)) / artwork.GetSize();
            DrawColoredPolygon(face, Disabled ? new Color(.64f, .69f, .77f) : Colors.White, uv, artwork);
        }
        else DrawString(GetThemeDefaultFont(), new Vector2(0,h*.6f), Text, HorizontalAlignment.Center, w, 18);
        DrawColoredPolygon([new(0,h), new(w-slant,h), new(w-slant+1,h-3), new(1,h-3)], edge);
        if (_selected && !Disabled)
            DrawColoredPolygon([new(slant,0), new(slant+18,0), new(slant-2,17)], edge);
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        if (Disabled || !_select(Hero)) return default;
        // The destination panel renders the actual portrait at combat scale.
        return GetInstanceId();
    }
}
