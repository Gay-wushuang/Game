using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class ReliefArrival : Control
{
    internal readonly record struct Line(UnitSlot Speaker, string Text);
    private record Portrait(Texture2D Art, UnitSlot Slot, Vector2 Center, float Eye, float EyeX, bool Flip);
    private readonly List<Portrait> _portraits = [];
    private Texture2D _landscape = null!;
    private Texture2D _enemyLandscape = null!;
    private Control _battlefield = null!;
    private UnitSlot[] _enemies = [];
    private Action<bool>? _presentation;
    private Tween? _change;
    private Line? _line;
    private float _cut, _panels;
    private int _generation;
    internal bool Playing => Visible;
    internal float Reveal => _cut;
    internal float PanelReveal => _panels;

    public override void _Ready()
    {
        Hide();
        MouseFilter = MouseFilterEnum.Stop;
        TextureFilter = TextureFilterEnum.Nearest;
        ZIndex = 140;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var skip = new Button { Name = "SkipArrival", Text = "跳过开场  Esc" };
        AddChild(skip);
        skip.SetAnchorsPreset(LayoutPreset.BottomRight);
        skip.OffsetLeft = -205;
        skip.OffsetRight = -30;
        skip.OffsetTop = -77;
        skip.OffsetBottom = -34;
        AcademyStyle.Button(skip, compact:true, hud:true);
        skip.Pressed += Skip;
        Resized += QueueRedraw;
    }

    internal async void Play(Texture2D landscape, Texture2D enemyLandscape, Control field,
        IEnumerable<UnitSlot> team, IEnumerable<UnitSlot> enemies, IReadOnlyList<Line> lines,
        bool reducedMotion, Action<bool> presentation)
    {
        Skip();
        _landscape = landscape;
        _enemyLandscape = enemyLandscape;
        _battlefield = field;
        _enemies = enemies.Where(slot => slot.Unit is {Alive:true}).OrderBy(slot => slot.Position.X).ToArray();
        _presentation = presentation;
        _cut = 0;
        _panels = 0;
        Modulate = Colors.White;
        var cast = team.Where(slot => slot.Unit is {Alive:true}).ToArray();
        _portraits.Clear();
        for (int i = 0; i < cast.Length; i++)
        {
            var slot = cast[i];
            if (slot.Unit?.Definition is not HeroDefinition hero ||
                (hero.battle_portrait ?? hero.artwork) is not { } texture) continue;
            var center = new Vector2((i + 1f) / (cast.Length + 1), .46f + .035f * (i % 2));
            _portraits.Add(new(texture,slot,center,hero.portrait_eye_y,hero.portrait_center_x,i < cast.Length / 2));
        }
        int generation = ++_generation;
        _line = lines.Count > 0 ? lines[0] : null;
        Show();
        presentation(true);
        QueueRedraw();
        foreach (var line in lines.Take(3))
        {
            _line = line;
            QueueRedraw();
            await Pause(Mathf.Clamp(.88 + line.Text.Length * .052,1.4,2.4));
            if (!IsInstanceValid(this) || !IsInsideTree() || generation != _generation) return;
        }
        _line = null;
        if (reducedMotion) { Skip(); return; }
        _change = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        _change.TweenMethod(Callable.From<float>(progress => { _cut = progress; QueueRedraw(); }),0f,1f,.86);
        _change.TweenMethod(Callable.From<float>(progress => { _panels = progress; QueueRedraw(); }),0f,1f,.76)
            .SetEase(Tween.EaseType.InOut).SetTrans(Tween.TransitionType.Sine);
        _change.TweenProperty(this,"modulate:a",0f,.16);
        _change.Finished += Skip;
    }

    internal void Skip()
    {
        if (!Playing) return;
        _generation++;
        _change?.Kill();
        _change = null;
        _line = null;
        Hide();
        _presentation?.Invoke(false);
        _presentation = null;
    }

    public override void _ExitTree()
    {
        _generation++;
        _change?.Kill();
        _presentation = null;
    }

    private async Task Pause(double seconds) =>
        await ToSignal(GetTree().CreateTimer(seconds, ignoreTimeScale:true), SceneTreeTimer.SignalName.Timeout);

    public override void _Draw()
    {
        if (_landscape == null || Size.X < 1 || Size.Y < 1) return;
        var local = GetGlobalTransformWithCanvas().AffineInverse();
        float center = (local * _battlefield.GetGlobalRect().GetCenter()).Y;
        float rise = BattleDecoration.Rise(_battlefield.Size.Y / 2);
        float left = Mathf.Lerp(-32,center+rise,_cut), right = Mathf.Lerp(-32,center-rise,_cut);
        float BelowCut(Vector2 point) => point.Y - Mathf.Lerp(left,right,point.X/Size.X);
        if (left > 0) DrawEnemyFrames(local,center+rise,point => -BelowCut(point));

        var source = _landscape.GetSize();
        var sample = Size * Mathf.Min(source.X/Size.X,source.Y/Size.Y) / source;
        DrawMasked(_landscape,new Rect2(Vector2.Zero,Size),new Rect2((Vector2.One - sample) / 2,sample),
            new Color("adb5ca"),BelowCut);
        foreach (var p in _portraits)
        {
            float height = Size.Y * (p.Art.GetSize().Aspect() < .58f ? 1.22f : .86f);
            var extent = new Vector2(height * p.Art.GetSize().Aspect(),height);
            var sprite = p.Slot.GetNodeOrNull<TextureRect>("%CharacterSprite");
            bool flip = sprite?.FlipH ?? p.Flip;
            var origin = p.Center * Size - new Vector2(extent.X * (flip ? 1 - p.EyeX : p.EyeX),height*p.Eye);
            if (sprite != null)
            {
                var actual = local * sprite.GetGlobalTransformWithCanvas();
                float blend = Mathf.SmoothStep(.1f,1,_cut);
                origin = origin.Lerp(actual.Origin,blend);
                extent = extent.Lerp(actual.BasisXform(sprite.Size),blend);
            }
            DrawMasked(p.Art,new Rect2(origin,extent),PortraitSample(flip),Colors.White,BelowCut);
        }
        if (_cut > 0)
        {
            DrawLine(new(0,left),new(Size.X,right),BattleDecoration.Ink,22,true);
            DrawLine(new(0,left),new(Size.X,right),BattleDecoration.Paper,14,true);
        }
        else if (_line is { } line && _portraits.FirstOrDefault(p=>p.Slot==line.Speaker) is { } actor)
            DrawLineBubble(line,actor.Center * Size);
    }

    private readonly record struct Seam(Vector2 Top, Vector2 Bottom)
    {
        internal float RightOf(Vector2 point) => (point-Top).Cross(Bottom-Top);
        internal float XAt(float y) => Mathf.Lerp(Top.X,Bottom.X,(y-Top.Y)/(Bottom.Y-Top.Y));
    }

    private void DrawEnemyFrames(Transform2D local, float stripHeight, Func<Vector2,float> aboveCut)
    {
        var strip = new Rect2(0,0,Size.X,stripHeight);
        var baseSample = BattleDecoration.EnemyScenerySample(strip.Size,_enemyLandscape);
        var tint = BattleDecoration.EnemySceneryTint;
        DrawMasked(_enemyLandscape,strip,baseSample,tint,aboveCut);

        var seams = _enemies.Take(Mathf.Max(0,_enemies.Length-1)).Select(slot =>
        {
            var (top,bottom) = slot.ArrivalSeam();
            return new Seam(local * top,local * bottom);
        }).ToArray();

        for (int i = 0; i < _enemies.Length; i++)
        {
            var slot = _enemies[i];
            if (slot.GetNodeOrNull<TextureRect>("%CharacterSprite") is not {Texture: {} art} sprite) continue;
            Seam? a = i > 0 ? seams[i-1] : null, b = i < seams.Length ? seams[i] : null;
            float delay = .21f * i / Mathf.Max(1,_enemies.Length-1);
            float focus = Mathf.SmoothStep(delay,delay+.72f,_panels);
            var actual = local * sprite.GetGlobalTransformWithCanvas();
            var extent = actual.BasisXform(sprite.Size);
            float eyeLine = stripHeight * .42f;
            float start = a?.XAt(eyeLine) ?? 0, end = b?.XAt(eyeLine) ?? Size.X;
            var anchor = new Vector2(Mathf.Lerp(start,end,.5f),eyeLine);
            float shift = (i % 2 == 0 ? -1 : 1) * (end-start);

            // Reframe the room and actor around this panel's sightline using one stationary matte.
            float push = Mathf.Sin(Mathf.Pi*focus);
            if (_panels > 0 && focus is > 0 and < 1)
            {
                var uvAnchor = baseSample.Position + anchor/strip.Size * baseSample.Size;
                var zoom = 1 - .22f * push;
                var offset = new Vector2(shift*.09f,-stripHeight*.09f) / strip.Size * baseSample.Size;
                var sample = new Rect2(uvAnchor + (baseSample.Position-uvAnchor)*zoom + offset*push,baseSample.Size*zoom);
                DrawMasked(_enemyLandscape,strip,sample,tint,aboveCut,a,b);
            }

            float magnification = Mathf.Lerp(.79f,1f,focus)+.078f*push;
            var origin = anchor + (actual.Origin-anchor)*magnification
                + new Vector2(shift*.12f,stripHeight*.035f)*(1-focus);
            DrawMasked(art,new Rect2(origin,extent*magnification),PortraitSample(sprite.FlipH),Colors.White,aboveCut,a,b);
        }

        float stroke = Mathf.SmoothStep(0,.42f,_panels);
        if (stroke <= 0) return;
        float spark = Mathf.Sin(Mathf.Pi*Mathf.SmoothStep(0,.75f,_panels));
        foreach (var edge in seams)
        {
            var top = new Vector2(edge.XAt(0),0);
            var bottom = top.Lerp(edge.Bottom,stroke);
            DrawLine(top,bottom,BattleDecoration.Ink,BattleDecoration.Gutter+5+8*spark,true);
            DrawLine(top,bottom,BattleDecoration.Paper,BattleDecoration.Gutter-2+6*spark,true);
            if (spark > .05f)
                DrawLine(top,bottom,new Color(AcademyStyle.Gold,spark*.8f),2,true);
        }
    }

    private static Rect2 PortraitSample(bool flipped) =>
        new(flipped ? Vector2.Right : Vector2.Zero,new Vector2(flipped ? -1 : 1,1));

    private void DrawMasked(Texture2D art, Rect2 destination, Rect2 sample, Color tint,
        Func<Vector2,float> cut, Seam? left = null, Seam? right = null)
    {
        var start = destination.Position;
        var end = destination.End;
        Vector2[] corners = [start,new(end.X,start.Y),end,new(start.X,end.Y)];
        var polygon = Clip(corners,cut);
        if (left is { } a) polygon = Clip(polygon,a.RightOf);
        if (right is { } b) polygon = Clip(polygon,p => -b.RightOf(p));
        if (polygon.Count < 3) return;
        Vector2 Uv(Vector2 point) => sample.Position + sample.Size * (point-start) / destination.Size;
        DrawColoredPolygon(polygon.ToArray(),tint,polygon.Select(Uv).ToArray(),art);
    }

    private static List<Vector2> Clip(IReadOnlyList<Vector2> polygon, Func<Vector2,float> distance)
    {
        var result = new List<Vector2>(polygon.Count+1);
        for (int i = 0; i < polygon.Count; i++)
        {
            var from = polygon[i];
            var to = polygon[(i+1)%polygon.Count];
            float a = distance(from), b = distance(to);
            if (a > 0) result.Add(from);
            if ((a > 0) != (b > 0)) result.Add(from.Lerp(to,a/(a-b)));
        }
        return result;
    }

    private void DrawLineBubble(Line line, Vector2 eye)
    {
        float width = Mathf.Min(Size.X * .33f, 480);
        float center = Mathf.Clamp(eye.X, width/2+24, Size.X-width/2-24);
        var box = new Rect2(center-width/2,eye.Y-151,width,90);
        var paper = BattleDecoration.Paper;
        DrawRect(box.Grow(3),BattleDecoration.Ink);
        DrawRect(box,paper);
        DrawColoredPolygon([new(eye.X-12,box.End.Y),new(eye.X+11,box.End.Y),new(eye.X,box.End.Y+26)],paper);
        ReliefArt.Text(this,line.Speaker.Unit!.Name,new Rect2(box.Position + new Vector2(16,8),new(width-32,26)),20,new Color("215a61"));
        ReliefArt.Text(this,line.Text,new Rect2(box.Position + new Vector2(16,36),new(width-32,45)),27,BattleDecoration.Ink);
    }
}
