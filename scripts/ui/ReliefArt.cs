using Godot;
using System.Collections.Generic;
using System.Linq;

// 从同场战斗的资源和历史数值重绘镜头。无需截取屏幕，也不会拍到弹窗、鼠标或上一帧的血条。
internal sealed class ReliefArt
{
    private sealed record Face(Texture2D Image, Vector2 Eye, float Scale, bool Flip);
    private readonly Dictionary<string, Face> _faces = [];
    internal static string Landscape(int act) => act switch { 1 => "forest", 2 => "archive", _ => "academy" };
    private readonly Texture2D[] _landscapes = Enumerable.Range(1,3).Select(a=>AcademyArt.Scenery(Landscape(a))).ToArray();
    private Texture2D? _archiveEnemy;
    internal Texture2D Scenery(int act) => _landscapes[act-1];
    internal Texture2D EnemyScenery(int act) => act == 2
        ? _archiveEnemy ??= GD.Load<Texture2D>("res://assets/art/story/relief/archive_enemy.png")
        : Scenery(act);
    internal readonly ReliefCardArt Cards = new();
    internal static readonly Color Dark = new("0b1323"), Teal = AcademyStyle.Mint,
        Cream = AcademyStyle.Paper, Gold = AcademyStyle.Gold, Red = AcademyStyle.Coral, Soft = AcademyStyle.Muted;
    internal ReliefArt(IEnumerable<CardDefinition> cards, IEnumerable<HeroDefinition> heroes, IEnumerable<MonsterDefinition> monsters)
    {
        Cards.Load(cards);
        foreach (var h in heroes)
            if ((h.battle_portrait ?? h.idle_artwork ?? h.artwork) is { } art)
                _faces[h.id.ToString()] = new(art, new(h.portrait_center_x, h.portrait_eye_y), h.portrait_zoom, false);
        foreach (var m in monsters)
            if (m.artwork is { } art) _faces[m.id.ToString()] = new(art, new(.51f,.32f), .84f, true);
    }

    // 文本与贴图共用局部坐标。按宽度收小长标题，保留汉字的完整轮廓。
    internal static void Text(Control c, string text, Rect2 rect, int size, Color color,
        HorizontalAlignment align = HorizontalAlignment.Left)
    {
        if (text.Length == 0 || rect.Size.X < 2) return;
        var font = c.GetThemeDefaultFont();
        while (size > 13 && font.GetStringSize(text, fontSize: size).X > rect.Size.X + .1f) size--;
        var p = new Vector2(rect.Position.X, rect.GetCenter().Y + (font.GetAscent(size)-font.GetDescent(size))*.5f);
        c.DrawString(font, p.Round(), text, align, rect.Size.X, size, color);
    }

    internal static void Tag(Control c, string text, Rect2 r, Color color, int size = 16)
    {
        var l = r.Position;
        var b = r.End;
        c.DrawColoredPolygon([l, new(b.X,l.Y), b - new Vector2(8,0), new(l.X,b.Y)], color);
        Text(c,text,new(l,b-l-new Vector2(6,0)),size,Dark,HorizontalAlignment.Center);
    }

    internal void Background(Control c, Rect2 r, Color tint, int act)
    {
        var image = Scenery(act);
        var dims = image.GetSize();
        var crop = r.Size * Mathf.Min(dims.X / r.Size.X, dims.Y / r.Size.Y);
        c.DrawTextureRectRegion(image, r, new((dims - crop) * .5f, crop), tint);
    }

    // 直接裁切纹理的 UV。分镜切线改变窗口，不拉伸画内的人物。
    internal void Strip(Control c, Rect2 r, IReadOnlyList<string> ids, string[]? focus = null)
    {
        if (ids.Count == 0) return;
        float w = r.Size.X / ids.Count, h = r.Size.Y, tilt = Mathf.Min(h*.15f,w*.22f);
        for (int i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            if (!_faces.TryGetValue(id, out var face)) continue;
            float left = r.Position.X + i*w, right = left+w;
            var a = new Vector2(left + (i == 0 ? 0 : tilt/2),r.Position.Y);
            var b = new Vector2(right + (i == ids.Count-1 ? 0 : tilt/2),r.Position.Y);
            var d = new Vector2(left - (i == 0 ? 0 : tilt/2),r.End.Y);
            var e = new Vector2(right - (i == ids.Count-1 ? 0 : tilt/2),r.End.Y);
            bool hot = focus?.Contains(id) == true;
            if (hot) c.DrawColoredPolygon([a,b,e,d],new Color(Teal,.16f));
            float aspect = (float)face.Image.GetWidth()/face.Image.GetHeight();
            float eye = face.Flip ? .37f : .40f;
            float scale = Mathf.Min(.48f / h / face.Scale,Mathf.Min(
                2*Mathf.Min(face.Eye.X,1-face.Eye.X)/(w+tilt),
                Mathf.Min(face.Eye.Y/eye, (1-face.Eye.Y)/(1-eye))/(h*aspect)));
            var step = new Vector2(face.Flip ? -scale : scale,scale*aspect);
            var anchor = new Vector2(left + w/2,r.Position.Y+h*eye);
            Vector2 UV(Vector2 pt) => face.Eye + (pt-anchor)*step;
            c.DrawColoredPolygon([a,b,e,d],focus is { Length:>0 } && !hot ? new Color("acbbd0") : Colors.White,
                [UV(a),UV(b),UV(e),UV(d)],face.Image);
            if (i>0)
            {
                c.DrawLine(a,d,Dark,6,true);
                c.DrawLine(a,d,Cream,2,true);
            }
            if (hot) c.DrawLine(a,b,Teal,4);
        }
    }
}
