using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static BattleCameraDirector;

public partial class ReliefArrival : Control
{
    internal readonly record struct Line(UnitSlot Speaker, string Text);
    private record Portrait(Texture2D Art, UnitSlot Slot, Vector2 Center, float Eye, float EyeX, bool Flip, Rect2 Bounds);
    private readonly List<Portrait> _portraits = [];
    private Texture2D _landscape = null!;
    private Texture2D _enemyLandscape = null!;
    private Control _battlefield = null!;
    private UnitSlot[] _allies = [], _enemies = [];
    private Action<bool>? _presentation;
    private Tween? _change;
    private Line? _line;
    private Entrance _shot;
    private int _generation;
    internal bool Playing => Visible;
    internal Entrance Shot => _shot;
    internal float Reveal => _shot.Cut;
    internal float PanelReveal => _shot.Focus;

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
        EntranceStyle style, bool reducedMotion, Action<bool> presentation)
    {
        Skip();
        _landscape = landscape;
        _enemyLandscape = enemyLandscape;
        _battlefield = field;
        _enemies = enemies.Where(slot => slot.Unit is {Alive:true}).OrderBy(slot => slot.Position.X).ToArray();
        _presentation = presentation;
        _shot = new(0,style);
        Modulate = Colors.White;
        _allies = team.Where(slot => slot.Unit is {Alive:true}).ToArray();
        _portraits.Clear();
        for (int i = 0; i < _allies.Length; i++)
        {
            var slot = _allies[i];
            if (slot.Unit?.Definition is not HeroDefinition hero ||
                (hero.battle_portrait ?? hero.artwork) is not { } texture) continue;
            var center = new Vector2((i+1f)/(_allies.Length+1),.46f+.035f*(i%2));
            var bounds = UnitSlot.ArtBounds(texture);
            _portraits.Add(new(texture,slot,center,hero.portrait_eye_y,hero.portrait_center_x,i < _allies.Length/2,
                new Rect2(bounds.Position/texture.GetSize(),bounds.Size/texture.GetSize())));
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
        if (reducedMotion) { Skip(); return; }
        _change = PlayEntrance(this,style,PresentShot,Skip);
    }

    private void PresentShot(Entrance next)
    {
        if (next.Style == EntranceStyle.Ambush && _shot.EnemyOpacity == 0 && next.EnemyOpacity == 1 &&
            DisplayServer.GetName() != "headless")
            AudioManager.Instance?.PlaySfx(GameSfx.VanguardAttack,1.15f,.75f,fromPosition:.08f);
        _shot = next;
        QueueRedraw();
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
        float left = Mathf.Lerp(-32,center+rise,Reveal), right = Mathf.Lerp(-32,center-rise,Reveal);
        float BelowCut(Vector2 point) => point.Y - Mathf.Lerp(left,right,point.X/Size.X);
        float AboveCut(Vector2 point) => -BelowCut(point);
        var enemySeams = _shot.EnemyOpacity > 0 ? Seams(this,_enemies) : [];
        if (left > 0)
            DrawEnemyScenery(this,_enemyLandscape,new Rect2(0,0,Size.X,center+rise),
                enemySeams,i => _shot.FocusOf(i,_enemies.Length),AboveCut);

        DrawMasked(this,_landscape,new Rect2(Vector2.Zero,Size),AllySample(Size,_landscape,_shot.AllyFocus),
            new Color("adb5ca"),BelowCut);
        BattleDecoration.DrawSceneryShade(this,_shot.Shade);
        if (_shot.EnemyOpacity > 0) DrawEnemyFrames(local,center+rise,AboveCut,enemySeams);

        var seams = (_shot.AllySeams > 0 ? Seams(this,_allies) : []).Select((edge,index) =>
        {
            float a = BelowCut(edge.Top), b = BelowCut(edge.Bottom);
            var start = edge.Top.Lerp(edge.Bottom,a/(a-b));
            float progress = _shot.AllySeam(index);
            var tip = start.Lerp(edge.Bottom,progress);
            return (Mask: edge with { TipY = progress < 1 ? tip.Y : null }, Start: start, Tip: tip);
        }).ToArray();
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
                origin = origin.Lerp(actual.Origin,_shot.AllyFocus);
                extent = extent.Lerp(actual.BasisXform(sprite.Size),_shot.AllyFocus);
            }
            int index = Array.IndexOf(_allies,p.Slot);
            Edge? a = index > 0 && index <= seams.Length ? seams[index-1].Mask : null;
            Edge? b = index < seams.Length ? seams[index].Mask : null;
            if (Reveal > 0)
            {
                float artLeft = flip ? 1-p.Bounds.End.X : p.Bounds.Position.X;
                float x = Mathf.Max(0,origin.X+extent.X*artLeft);
                if (a is { } edge) x = Mathf.Max(x,edge.AtY(Mathf.Max(left,right)).X);
                float safeTop = -BelowCut(new Vector2(x,0))+BattleDecoration.Gutter;
                float limit = safeTop-extent.Y*p.Bounds.Position.Y;
                float contact = Mathf.Max(0,1-Mathf.Abs(origin.Y-limit)/32f);
                origin.Y = Mathf.Max(origin.Y,limit)+8*contact*contact*(1-_shot.AllyFocus);
            }
            DrawMasked(this,p.Art,new Rect2(origin,extent),PortraitSample(flip),Colors.White,BelowCut,a,b);
        }
        if (Reveal > 0)
        {
            foreach (var (_,start,tip) in seams)
                if (start.DistanceSquaredTo(tip) > 1) DrawGutter(start,tip);
            var cutStart = new Vector2(0,left);
            var cutEnd = new Vector2(Size.X,right);
            float impact = _shot.Impact;
            DrawLine(cutStart,cutEnd,BattleDecoration.Ink,BattleDecoration.Gutter+7+19*impact,true);
            DrawLine(cutStart,cutEnd,BattleDecoration.Paper,BattleDecoration.Gutter+7*impact,true);
            if (impact > 0)
                DrawLine(cutStart,cutEnd,new Color(AcademyStyle.Gold,.7f*impact),3,true);
        }
        if (_shot.DialogueOpacity > 0 && _line is { } line &&
            _portraits.FirstOrDefault(p=>p.Slot==line.Speaker) is { } actor)
            DrawLineBubble(line,actor.Center * Size,_shot.DialogueOpacity);
    }

    private void DrawEnemyFrames(Transform2D local, float stripHeight, Func<Vector2,float> aboveCut, Edge[] seams)
    {
        for (int i = 0; i < _enemies.Length; i++)
        {
            var slot = _enemies[i];
            if (slot.GetNodeOrNull<TextureRect>("%CharacterSprite") is not {Texture: {} art} sprite) continue;
            Edge? a = i > 0 ? seams[i-1] : null, b = i < seams.Length ? seams[i] : null;
            float focus = _shot.FocusOf(i,_enemies.Length);
            var actual = local * sprite.GetGlobalTransformWithCanvas();
            var extent = actual.BasisXform(sprite.Size);
            float eyeLine = stripHeight * .42f;
            float start = a?.AtY(eyeLine).X ?? 0, end = b?.AtY(eyeLine).X ?? Size.X;
            var anchor = new Vector2(Mathf.Lerp(start,end,.5f),eyeLine);
            float shift = (i % 2 == 0 ? -1 : 1) * (end-start);
            float panelTop = (local * slot.GetGlobalTransformWithCanvas()).Origin.Y;

            float magnification = Mathf.Lerp(.86f,1f,focus);
            var origin = anchor + (actual.Origin-anchor)*magnification
                + new Vector2(shift*.07f,stripHeight*.025f)*(1-focus);
            DrawMasked(this,art,new Rect2(origin,extent*magnification),PortraitSample(sprite.FlipH),
                new Color(Colors.White,_shot.EnemyOpacity),p => aboveCut(p)-8,a,b,top:panelTop);
        }

        float spark = _shot.Style == EntranceStyle.Ambush ? _shot.Impact
            : Mathf.Sin(Mathf.Pi*Mathf.SmoothStep(0,.75f,PanelReveal));
        foreach (var edge in seams)
        {
            var bottom = edge.Top.Lerp(edge.Bottom,_shot.EnemySeams);
            DrawGutter(edge.Top,bottom,spark);
            if (spark > .05f)
                DrawLine(edge.Top,bottom,new Color(AcademyStyle.Gold,spark*.8f),2,true);
        }
    }

    private void DrawGutter(Vector2 start, Vector2 end, float spark = 0)
    {
        DrawLine(start,end,BattleDecoration.Ink,BattleDecoration.Gutter+5+8*spark,true);
        DrawLine(start,end,BattleDecoration.Paper,BattleDecoration.Gutter-2+6*spark,true);
    }

    private void DrawLineBubble(Line line, Vector2 eye, float opacity)
    {
        float width = Mathf.Min(Size.X * .33f, 480);
        float center = Mathf.Clamp(eye.X, width/2+24, Size.X-width/2-24);
        var box = new Rect2(center-width/2,eye.Y-151,width,90);
        var paper = new Color(BattleDecoration.Paper,opacity);
        var ink = new Color(BattleDecoration.Ink,opacity);
        DrawRect(box.Grow(3),ink);
        DrawRect(box,paper);
        DrawColoredPolygon([new(eye.X-12,box.End.Y),new(eye.X+11,box.End.Y),new(eye.X,box.End.Y+26)],paper);
        ReliefArt.Text(this,line.Speaker.Unit!.Name,new Rect2(box.Position + new Vector2(16,8),new(width-32,26)),20,new Color(new Color("215a61"),opacity));
        ReliefArt.Text(this,line.Text,new Rect2(box.Position + new Vector2(16,36),new(width-32,45)),27,ink);
    }
}
