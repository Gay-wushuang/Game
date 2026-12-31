using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Comic shots use the current battle layout and its textures. Only playback owns a tween.
internal static class BattleCameraDirector
{
    private const float CutLanded = 1.00f;
    private const float FramesLanded = 1.73f;
    private const float AmbushHit = .46f;
    private const float AmbushReady = .95f;

    internal enum EntranceStyle { Establishing, Ambush }

    internal readonly record struct Entrance(float Time, EntranceStyle Style)
    {
        private bool Ambush => Style == EntranceStyle.Ambush;
        private float Break => Time < AmbushHit ? 0 : 1;
        internal float Cut => Ambush ? Mathf.Pow(Fraction(.22f,AmbushHit,Time),2) : Ease(.12f,CutLanded,Time);
        internal float AllySeams => AllySeam(0);
        internal float EnemySeams => Ambush ? Break : Ease(CutLanded,1.33f,Time);
        internal float EnemyOpacity => Ambush ? Break : Ease(CutLanded,1.37f,Time);
        internal float AllyFocus => Ambush
            ? .93f*Ease(.22f,AmbushHit,Time)+.07f*Ease(.54f,.80f,Time)
            : Ease(0,1.19f,Time);
        internal float Focus => Ambush ? Ease(.54f,AmbushReady,Time) : Ease(CutLanded,FramesLanded,Time);
        internal float Shade => Ambush ? Ease(.25f,.66f,Time) : Ease(.27f,FramesLanded,Time);
        internal float DialogueOpacity => Ambush ? 1-Ease(0,.06f,Time) : 1-Ease(0,.16f,Time);
        internal float Impact => Ambush ? Break*(1-Ease(.50f,.64f,Time)) : 0;

        internal float AllySeam(int index) =>
            Ambush ? Ease(.26f+.021f*index,.46f+.021f*index,Time)
                : Ease(.24f+.05f*index,.89f+.05f*index,Time);

        internal float FocusOf(int index, int count)
        {
            float order = (float)index/Mathf.Max(1,count-1);
            if (Ambush) return Break*(.84f+.16f*Ease(.54f+.06f*order,.87f+.06f*order,Time));
            float delay = .10f*order;
            return Ease(CutLanded+delay,FramesLanded-.10f+delay,Time);
        }
    }

    internal static Tween PlayEntrance(Control layer, EntranceStyle style, Action<Entrance> show, Action finished)
    {
        // Tracks overlap on one clock so one movement can carry into the next.
        var tween = layer.CreateTween();
        float duration = style == EntranceStyle.Ambush ? AmbushReady : FramesLanded;
        tween.TweenMethod(Callable.From<float>(t => show(new(t,style))),0f,duration,duration);
        tween.TweenProperty(layer,"modulate:a",0f,style == EntranceStyle.Ambush ? .12 : .20)
            .SetTrans(Tween.TransitionType.Sine);
        tween.Finished += finished;
        return tween;
    }

    private static float Ease(float from, float to, float time)
    {
        float t = Fraction(from,to,time);
        return t*t*t * (t*(t*6-15)+10);
    }

    private static float Fraction(float from, float to, float time) =>
        Mathf.Clamp((time-from)/(to-from),0,1);

    internal readonly record struct Edge(Vector2 Top, Vector2 Bottom, float? TipY = null)
    {
        internal float RightOf(Vector2 point) => (point-Top).Cross(Bottom-Top);
        internal Vector2 AtY(float y) => Top.Lerp(Bottom,(y-Top.Y)/(Bottom.Y-Top.Y));
    }

    internal static Edge[] Seams(Control layer, IReadOnlyList<UnitSlot> panels)
    {
        var local = layer.GetGlobalTransformWithCanvas().AffineInverse();
        return panels.Take(Mathf.Max(0,panels.Count-1)).Select(slot =>
        {
            var (top,bottom) = slot.ShotSeam();
            return new Edge(local * top,local * bottom);
        }).ToArray();
    }

    internal static Rect2 AllySample(Vector2 size, Texture2D scenery, float focus)
    {
        var source = scenery.GetSize();
        var crop = size * Mathf.Min(source.X/size.X,source.Y/size.Y) / source;
        return Zoom(new Rect2((Vector2.One-crop)/2,crop),new(.5f,.56f),.11f*focus);
    }

    internal static void DrawEnemyScenery(Control layer, Texture2D scenery, Rect2 strip,
        Edge[] seams, Func<int,float> focus, Func<Vector2,float> matte)
    {
        var sample = BattleDecoration.EnemyScenerySample(strip.Size,scenery);
        for (int i = 0; i <= seams.Length; i++)
        {
            Edge? left = i > 0 ? seams[i-1] : null, right = i < seams.Length ? seams[i] : null;
            float y = strip.Size.Y * .43f;
            float x = ((left?.AtY(y).X ?? 0)+(right?.AtY(y).X ?? strip.Size.X)) * .5f;
            var framed = Zoom(sample,new(x/strip.Size.X,.43f),.17f*focus(i));
            DrawMasked(layer,scenery,strip,framed,BattleDecoration.EnemySceneryTint,matte,left,right);
        }
    }

    private static Rect2 Zoom(Rect2 sample, Vector2 anchor, float amount) =>
        new(sample.Position + sample.Size * anchor * amount,sample.Size * (1-amount));

    internal static Rect2 PortraitSample(bool flipped) =>
        new(flipped ? Vector2.Right : Vector2.Zero,new Vector2(flipped ? -1 : 1,1));

    internal static void DrawMasked(Control layer, Texture2D art, Rect2 destination, Rect2 sample,
        Color tint, Func<Vector2,float> matte, Edge? left = null, Edge? right = null, float? top = null)
    {
        if (!destination.HasArea() || tint.A <= 0) return;
        var start = destination.Position;
        var end = destination.End;
        Vector2[] corners = [start,new(end.X,start.Y),end,new(start.X,end.Y)];
        var polygon = Clip(corners,matte);
        if (top is { } y) polygon = Clip(polygon,p => p.Y-y);
        Vector2 Uv(Vector2 point) => sample.Position + sample.Size * (point-start) / destination.Size;
        DrawPiece(polygon,left,right);

        void DrawPiece(List<Vector2> piece, Edge? a, Edge? b)
        {
            if (piece.Count < 3) return;
            if (a is { TipY: float leftTip } partialLeft)
            {
                DrawPiece(Clip(piece,p => leftTip-p.Y),partialLeft with { TipY = null },b);
                DrawPiece(Clip(piece,p => p.Y-leftTip),null,b);
                return;
            }
            if (b is { TipY: float rightTip } partialRight)
            {
                DrawPiece(Clip(piece,p => rightTip-p.Y),a,partialRight with { TipY = null });
                DrawPiece(Clip(piece,p => p.Y-rightTip),a,null);
                return;
            }
            if (a is { } fullLeft) piece = Clip(piece,fullLeft.RightOf);
            if (b is { } fullRight) piece = Clip(piece,p => -fullRight.RightOf(p));
            if (piece.Count >= 3)
                layer.DrawColoredPolygon(piece.ToArray(),tint,piece.Select(Uv).ToArray(),art);
        }
    }

    private static List<Vector2> Clip(IReadOnlyList<Vector2> polygon, Func<Vector2,float> distance)
    {
        var result = new List<Vector2>(polygon.Count+1);
        for (int i = 0; i < polygon.Count; i++)
        {
            var from = polygon[i];
            var to = polygon[(i+1)%polygon.Count];
            float a = distance(from), b = distance(to);
            if (a >= 0) result.Add(from);
            if (a < 0 && b > 0 || a > 0 && b < 0) result.Add(from.Lerp(to,a/(a-b)));
        }
        return result;
    }
}
