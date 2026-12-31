using Godot;
using System.Collections.Generic;
using static BattleDecoration;

public partial class UnitSlot
{
    private static readonly Dictionary<string, Rect2> Bounds = new();
    private bool _storyFraming;
    private Color Accent => Enemy ? Foe : Ally;
    private bool Focused => _selected || _dragTarget || _preview.Length != 0 || Previewing;
    private float RowWidth => GetParent() is Control row ? Mathf.Max(Size.X, row.Size.X) : Size.X;
    private float Wide => Mathf.SmoothStep(.29f,.49f,Size.X / Mathf.Max(RowWidth,1));
    private float Lean => Mathf.Min(64, Size.Y * .138f) * (Enemy ? -1 : 1);
    private bool First => Position.X <= .5f;
    private bool Last => Position.X + Size.X >= RowWidth - .5f;
    private float Left(float t) => First ? 0 : (1 - t * 2) * Lean;
    private float Right(float t) => Size.X + (Last ? 0 : (1 - t * 2) * Lean);
    private float RowInset => Enemy && GetParent() is HBoxContainer row ? row.Position.X : 0;
    private float Slope => -2 * Rise(Size.Y) / Mathf.Max(RowWidth + 2*RowInset, 1);
    private float Cut(float x) => (Enemy ? Size.Y : 0) + Rise(Size.Y) + Slope * (RowInset + Position.X + x);
    // The outside edge stays vertical. A shrinking end panel can otherwise
    // cross its slanted neighbour at the bottom before the fold finishes.
    private bool Drawable => Size.Y > 5 && Size.X > (First || Last ? Mathf.Abs(Lean) * 2 + 8 : 16);

    public override bool _HasPoint(Vector2 p)
    {
        if (!_open || !Drawable) return false;
        if (Enemy ? p.Y < 0 || p.Y >= Cut(p.X) : p.Y < Cut(p.X) || p.Y >= Size.Y * 1.48f) return false;
        float t = p.Y / Size.Y;
        return p.X >= Left(t) && p.X < Right(t);
    }

    // Solve x = x0 + lean * (1 - 2*y/h) and y = cut(x) at the same time.
    private Vector2 Join(bool right)
    {
        float x0 = right ? Size.X : 0;
        float lean = (right ? Last : First) ? 0 : Lean;
        float y = Cut(x0 + lean) / (1 + 2 * lean * Slope / Size.Y);
        return new(right ? Right(y/Size.Y) : Left(y/Size.Y), y);
    }

    internal (Vector2 Top, Vector2 Bottom) ShotSeam()
    {
        var canvas = GetGlobalTransformWithCanvas();
        var join = canvas * Join(true);
        return Enemy ? (canvas * new Vector2(Right(0),0), join)
            : (join, canvas * new Vector2(Right(1.5f),Size.Y*1.5f));
    }

    internal void UseStoryFraming()
    {
        if (_storyFraming) return;
        _storyFraming = true;
        LayoutArt();
    }

    internal static Rect2 ArtBounds(Texture2D texture)
    {
        if (Bounds.TryGetValue(texture.ResourcePath,out var bounds)) return bounds;
        using var image = texture.GetImage();
        bounds = image == null ? new Rect2(Vector2.Zero,texture.GetSize()) : VisibleArtBounds(image);
        return Bounds[texture.ResourcePath] = bounds.HasArea() ? bounds : new Rect2(Vector2.Zero,texture.GetSize());
    }

    private static Rect2I VisibleArtBounds(Image image)
    {
        if (image.GetFormat() != Image.Format.Rgba8) return image.GetUsedRect();
        // 极低不透明度的边缘残留不该改变半身取景的留白和眼位。
        int width = image.GetWidth(), height = image.GetHeight();
        int left = width, top = height, right = -1, bottom = -1;
        byte[] pixels = image.GetData();
        for (int y = 0; y < height; y++)
        {
            int alpha = (y*width)*4+3;
            for (int x = 0; x < width; x++, alpha += 4)
            {
                if (pixels[alpha] < 16) continue;
                left = Mathf.Min(left,x);
                top = Mathf.Min(top,y);
                right = Mathf.Max(right,x);
                bottom = y;
            }
        }
        return right < left ? image.GetUsedRect() : new Rect2I(left,top,right-left+1,bottom-top+1);
    }

    private void RedrawPanel()
    {
        QueueRedraw();
        _crop.SetShaderParameter("panel_origin", GlobalPosition);
        _crop.SetShaderParameter("panel_size", Size);
        _crop.SetShaderParameter("edge_slant", new Vector2(Left(0), Right(0) - Size.X));
        _crop.SetShaderParameter("center_line", new Vector2(Cut(0), Slope));
        _crop.SetShaderParameter("enemy", Enemy);
        _crop.SetShaderParameter("placing", _placement);
        _caption.QueueRedraw();
    }

    private float PortraitX
    {
        get
        {
            if (First && Last) return Size.X * .455f;
            float bias = Enemy ? .085f : -.055f;
            return Size.X * (.5f + (First ? bias : -bias) * Wide);
        }
    }

    private void LayoutArt()
    {
        if (_portrait == null) return;
        RedrawPanel();
        if (_skill.Visible)
        {
            float buttonX = Mathf.Max(12, Size.X - _skill.Size.X - 20);
            _skill.Position = new Vector2(buttonX, Mathf.Max(12, Cut(buttonX) + 22));
        }
        var texture = _portrait.Texture;
        if (texture == null || Size.Y < 2) return;
        var definition = Previewing ? PlacementHero?.Definition : Unit?.Definition as HeroDefinition;
        bool closeup = definition != null && definition.battle_portrait == texture;
        _crop.SetShaderParameter("closeup", closeup);
        _crop.SetShaderParameter("tethered", _storyFraming || closeup && definition!.portrait_bleed_top);
        if (closeup)
        {
            LayoutPortrait(definition!, texture);
            return;
        }
        _portrait.FlipH = Enemy;
        var bounds = ArtBounds(texture);
        var hero = Previewing || Unit?.Definition is HeroDefinition;
        float scale = Mathf.Min(7.35f, Size.Y / (bounds.Size.Y * (hero ? (Enemy ? .535f : .455f) : .84f)));
        float x = Enemy ? texture.GetWidth() - bounds.GetCenter().X : bounds.GetCenter().X;
        float center = PortraitX;
        float top = Enemy ? Size.Y * .065f
            : Cut(center) + Size.Y * (_placement ? .045f : -.103f);
        if (_storyFraming)
        {
            scale *= Enemy ? 1.07f : 1.06f;
            top = StoryHeadTop(top);
        }
        _portrait.Size = (texture.GetSize() * scale).Round();
        _portrait.Position = new Vector2(center - x * scale, top - bounds.Position.Y * scale).Round();
        _portrait.PivotOffset = new Vector2(x * scale, bounds.Position.Y * scale + Size.Y * .44f);
    }

    private void LayoutPortrait(HeroDefinition hero, Texture2D texture)
    {
        // 按画格在整排中的实际位置朝向中央，空位收起后逻辑编号不参与取景。
        float middle = Position.X + Size.X * .5f - RowWidth * .5f;
        _portrait.FlipH = Mathf.Abs(middle) <= 1 ? !Enemy : middle < 0;
        float share = Size.X / Mathf.Max(1, RowWidth);
        float room = Mathf.SmoothStep(.2f, Enemy ? 1f / 3 : .25f, share);
        float aspect = texture.GetSize().Aspect();
        float height, top;
        if (aspect <= .6f)
        {
            // 纵向全身图保留了原画的透明留白。按眼位取上半身，窄长画布适当放大。
            float scale = Enemy ? Mathf.Lerp(2.45f, 2.67f, room) : Mathf.Lerp(2.58f, 2.76f, room);
            if (hero.portrait_bleed_top) scale *= .91f;
            height = Size.Y * scale * (1 + Mathf.Max(0, .5f - aspect)) * hero.portrait_zoom;
            float eyes = Enemy ? Size.Y * .405f
                : Cut(PortraitX) + Size.Y * (_placement ? .41f : hero.portrait_bleed_top ? .31f : .275f);
            top = eyes - height * hero.portrait_eye_y;
        }
        else
        {
            // 已构图的横版及方形半身像沿用原有取景。
            height = Size.Y * (Enemy ? Mathf.Lerp(1.185f, 1.365f, room) : Mathf.Lerp(1.37f, 1.45f, room)) * hero.portrait_zoom;
            if (hero.portrait_bleed_top)
                height = Mathf.Clamp(Size.X * .99f, Size.Y * 1.16f, height);
            top = Enemy
                ? (hero.portrait_bleed_top ? 0 : Size.Y * Mathf.Lerp(First ? .145f : .066f, .055f, room))
                : Cut(PortraitX) + Size.Y * (hero.portrait_bleed_top ? -.065f : _placement ? .045f : -.107f);
        }

        if (_storyFraming)
        {
            float zoom = Enemy ? 1.07f : 1.06f;
            top -= height * hero.portrait_eye_y * (zoom-1);
            height *= zoom;
            float transparentTop = ArtBounds(texture).Position.Y * height / texture.GetHeight();
            // 椿偶头顶的牵线可以延伸到分镜外。按线头限位会把她的眼睛推到名条下面。
            if (!hero.portrait_bleed_top) top = StoryHeadTop(top+transparentTop)-transparentTop;
        }

        // 沿眼睛所在高度取斜切画格的中心，直接从原图采样到最终显示尺寸。
        float eyeLine = (top + height * hero.portrait_eye_y) / Size.Y;
        float center = PortraitX + (Left(eyeLine) + Right(eyeLine) - Size.X) * .5f;
        _portrait.Size = new Vector2(height * texture.GetWidth() / texture.GetHeight(), height).Round();
        float faceX = _portrait.Size.X * (_portrait.FlipH ? 1 - hero.portrait_center_x : hero.portrait_center_x);
        _portrait.Position = new Vector2(center - faceX, top).Round();
        _portrait.PivotOffset = new Vector2(faceX, height * .35f);
    }

    private float StoryHeadTop(float top) => Mathf.Max(top,Enemy ? Gutter : Cut(Left(0))+Gutter);

    public override void _Draw()
    {
        if (!Drawable) return;
        var w = Size.X;
        var h = Size.Y;
        var a = Join(false);
        var b = Join(true);
        var farL = Enemy ? new Vector2(Left(0),0) : new Vector2(Left(1.5f),h*1.5f);
        var farR = Enemy ? new Vector2(Right(0),0) : new Vector2(Right(1.5f),h*1.5f);
        var inset = Vector2.Down * (Enemy ? -1 : 1) * (Gutter / 2 + 2);
        Vector2[] shape = [a+inset,b+inset,farR,farL];
        var wash = Enemy ? new Color("e29376", .12f) : new Color("13556a",.13f);
        if (_placement) wash = Previewing ? new Color(Ally,.38f) : new Color(Ink,Occupied ? .22f : .42f);
        if (Focused && !_placement) wash = new Color(Accent,.2f);
        var fade = new Color(wash, 0);
        DrawPolygon(shape, [wash,wash,fade,fade]);
        if (Occupied || Previewing)
        {
            // Ink accents follow the cut without reprinting the scenery in every frame.
            for (int side = 0; side < 2; side++)
            {
                var edge = (side == 0 ? a : b) + inset;
                var end = side == 0 ? farL : farR;
                var sign = side == 0 ? 1 : -1;
                for (int k=0; k<10; k++)
                {
                    var origin = edge.Lerp(end,.04f + .076f*k) + Vector2.Right*sign*8;
                    var length = Mathf.Min(240,w*(.05f + (k*7%11)*.014f));
                    var tip = origin.Lerp(new Vector2(PortraitX, h*.46f),length/w);
                    DrawColoredPolygon([origin,tip,origin+Vector2.Down*(k%3==0 ? 4 : 1.5f)],
                        new Color(Ink, .25f));
                }
            }
        }
        if (!Last)
        {
            var start = b + (farR-b).Normalized() * (Gutter*.5f);
            DrawLine(start,farR,Ink,Gutter+5,true);
            DrawLine(b,farR,Paper,Gutter-2,true);
        }
        if (Focused || _legalCardTarget || _storyTarget)
        {
            var edge = Focused ? Accent : new Color(AcademyStyle.Gold, .85f);
            float stroke = Focused || _storySelected ? 6 : 3;
            DrawLine(a+inset,b+inset,edge,stroke,true);
            if (!First) DrawLine(a+inset,farL,edge,stroke,true);
            if (!Last) DrawLine(b+inset,farR,edge,stroke,true);
        }
    }



    private string _intent = "";
    private Color _intentTone;
    private bool _lessonFocus;
    private bool _turnPreview;

    internal void SetTurnPreview(bool show)
    {
        _turnPreview = show;
        _caption.QueueRedraw();
    }

    internal void SetLessonFocus(bool focus)
    {
        if (_lessonFocus == focus) return;
        _lessonFocus = focus;
        _caption.QueueRedraw();
    }

    internal void SetBattleIntent(string text, Color tone)
    {
        if (_intent == text && _intentTone == tone) return;
        _intent = text;
        _intentTone = tone;
        _caption.QueueRedraw();
    }

    private void DrawCaption()
    {
        if (!Drawable || Size.X < 205) return;
        var w = Size.X;
        var h = Size.Y;
        var font = _captionFont;
        void Type(string text, float x, float baseline, int size, Color color, float width = -1, bool centered = false) =>
            _caption.DrawString(font,new Vector2(x,baseline).Round(),text,
                centered ? HorizontalAlignment.Center : HorizontalAlignment.Left,width,size,color);
        void Strip(float x, float y, float width, float height, Color color, float tilt = 11) =>
            _caption.DrawColoredPolygon([new(x+tilt,y),new(x+width,y),new(x+width-tilt,y+height),new(x,y+height)],color);

        if (_placement)
        {
            var mark = Join(false) + new Vector2(15,26);
            Strip(mark.X,mark.Y,61,38,Previewing ? Ally : new Color(Ink,.82f),8);
            Type($"{SlotIndex+1:00}",mark.X,mark.Y+28,24,Previewing ? Ink : Paper,60,true);
            if (!Occupied && !Previewing)
            {
                var cross = new Vector2(w*.5f, h*.5f);
                var tint = new Color(Paper,.74f);
                DrawCross(_caption,cross,tint);
                return;
            }
        }

        var unit = Previewing ? PlacementHero?.State : Unit;
        if (unit == null || !Occupied && !Previewing) return;
        var tone = _placement && Occupied ? new Color("c4d1d8") : Accent;
        float y = _placement ? h*.66f : Enemy ? h*.425f + Cut(w/2)*.24f : h*.535f + Cut(w/2)*.24f;
        if (!_placement && unit.Definition is HeroDefinition hero) y += h*hero.portrait_caption_offset;
        if (_storyFraming && !Enemy && !_placement && unit.Definition is HeroDefinition subject)
        {
            // 名条上方还需留出一行状态。靠外侧分镜可以下移，中央位置给手牌留空。
            float eyes = _portrait.Position.Y + _portrait.Size.Y * subject.portrait_eye_y;
            float safe = Mathf.Min(eyes + h*.145f, h*(First || Last ? .72f : .56f));
            y = Mathf.Max(y, safe);
        }
        float t = (y+38)/h;
        float width = Mathf.Min(272, Right(t) - Left(t) - 48);
        if (width < 200) return;
        float x = (Left(t)+Right(t)-width)/2;
        if (First && Last) x = PortraitX + Mathf.Min(w*.103f,212);
        else if (Wide > 0)
        {
            bool labelRight = First;
            float target = PortraitX + (labelRight ? 1 : -1) * 166 - (labelRight ? 0 : width);
            x = Mathf.Lerp(x,target,Wide);
        }
        x = Mathf.Clamp(x,Left(t)+22,Right(t)-width-22);
        int bonus = Previewing ? _placementHp : 0;
        int hp = unit.Hp+bonus, max = unit.MaxHp+bonus;
        // 跟着名条移动，避免用分镜中心作锚点时压住人物或消失在立绘后方。
        if (_lessonFocus && !_placement && !_turnPreview)
        {
            var edge = new Vector2(x-3,y+17);
            _caption.DrawColoredPolygon([edge+new Vector2(-28,-19),edge+new Vector2(7,0),edge+new Vector2(-28,19)],Ink);
            _caption.DrawColoredPolygon([edge+new Vector2(-24,-12),edge,edge+new Vector2(-24,12)],AcademyStyle.Gold);
        }
        if (_compactCaption && !_hovered && !Focused && _intent.Length == 0 && !_placement)
        {
            var value = unit.ShieldPoints > 0 ? $"{hp}/{max}  +{unit.ShieldPoints}盾" : $"{hp}/{max}";
            Strip(x,y,width,35,new Color(Ink,.92f),7);
            Type(unit.Name,x+15,y+24,19,Paper,width*.47f);
            Type(value,x+width*.53f,y+24,18,tone,width*.42f);
            float fill = (width-15) * Mathf.Clamp((float)hp/Mathf.Max(1,max),0,1);
            Strip(x,y+35,width-15,5,new Color("455067"),1);
            if (fill > 1) Strip(x,y+35,fill,5,tone,1);
            return;
        }
        Strip(x+4,y+5,width,76,new Color(Ink,.36f));
        Strip(x,y,width,76,new Color(Ink,.96f));
        if (!_placement)
        {
            Strip(x+4,y,53,33,tone,7);
            Type($"{SlotIndex+1:00}",x+7,y+25,21,Ink,46,true);
        }
        var nx = _placement ? 20 : 66;
        var nameWidth = width - nx - 74;
        var nameSize = Mathf.Clamp(Mathf.FloorToInt(nameWidth / Mathf.Max(1, unit.Name.Length)), 14, 21);
        Type(unit.Name,x+nx,y+25,nameSize,Paper,nameWidth);
        Type($"攻 {unit.Attack}",x+width-77,y+25,17,Paper,72);
        Type($"HP {hp}/{max}",x+18,y+57,18,Paper,width-66);
        if (unit.Star > 0) Type($"★{unit.Star}",x+width-65,y+57,17,new Color("ffdb86"));
        else if (_classIcon != null)
            _caption.DrawTextureRect(_classIcon,new Rect2(x+width-49,y+36,24,24),false);
        var ratio = Mathf.Clamp((float)hp/Mathf.Max(1,max),0,1);
        Strip(x+1,y+68,width-14,7,new Color("455067"),1);
        if (ratio > .01f) Strip(x+1,y+68,(width-14)*ratio,7,tone,1);
        for (var i = 1; i < 5; i++) Strip(x+1+(width-14)*i/5f,y+68,4,7,Ink,2);
        bool showPreview = _preview.Length > 0 && !_turnPreview;
        var note = Previewing ? (GetViewport().GuiIsDragging() ? "松开部署" : "点击部署")
            : showPreview ? DisplayText : _placement ? "已驻守" : StatusSummary(unit);
        if (note.Length > 0)
        {
            Strip(x+10,y-34,width-14,32,showPreview ? new Color("ffcf78") : tone,7);
            Type(note,x+14,y-11,17,Ink,width-32,true);
        }
        if (_intent.Length > 0 && !_placement)
        {
            Strip(x-6,y+78,width-14,30,_intentTone,7);
            Strip(x+4,y+78,width-24,30,new Color(Ink,.92f),7);
            Type(_intent,x+9,y+100,18,_intentTone,width-36,true);
        }
        if (bonus != 0)
        {
            Strip(x-3,y+76,width-13,32,Ink,7);
            Type($"队长加成   {unit.MaxHp} + {bonus}",x+1,y+99,17,Ally,width-22,true);
        }
    }

    private static void DrawCross(Control layer, Vector2 p, Color tint)
    {
        layer.DrawLine(p-Vector2.Right*18,p+Vector2.Right*18,tint,4);
        layer.DrawLine(p-Vector2.Down*18,p+Vector2.Down*18,tint,4);
    }
}
