using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static ReliefArt;

/// <summary>每次行动向右一列。每个结局占一行，父节点居于各子分支之间。</summary>
public partial class ReliefMap : Control
{
    private const float Step = 1.16f;
    private static readonly Vector2 Frame = new(268, 196), Space = new(358, 254);
    private static readonly Color Quiet = new("637d9e");
    public int CurrentIndex { get; private set; }
    public int SelectedIndex { get; private set; }
    public float Zoom { get; private set; } = 1;
    public IReadOnlyList<ReliefMoment> Moments { get; private set; } = [];
    internal ReliefArt Art { get; set; } = null!;
    internal event Action<int>? Selected;
    internal event Action<float>? ZoomChanged;
    private readonly HashSet<int> _current = [], _preview = [];
    private Vector2[] _pos = [];
    private List<int>[] _children = [];
    private Rect2 _bounds;
    private Vector2 _pan, _start, _origin;
    private int _hover = -1;
    private MouseButton _button;
    private bool _drag, _overview, _opening;
    private Vector2 _oldSize;
    internal int Routes { get; private set; }

    public override void _Ready()
    {
        TextureFilter = TextureFilterEnum.Nearest;
        ClipContents = true;
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        MouseExited += () => Hover(-1);
        Resized += () =>
        {
            if (IsVisibleInTree() && Moments.Count > 0)
            {
                if (_opening) OpenAtCurrent();
                else if (_overview) FitAll();
                else { _pan += (Size - _oldSize) * .5f; QueueRedraw(); }
            }
            _oldSize = Size;
        };
    }

    internal void Bind(IReadOnlyList<ReliefMoment> moments, int current)
    {
        Moments = moments;
        _button = MouseButton.None;
        _drag = false;
        _opening = true;
        _hover = -1;
        CurrentIndex = SelectedIndex = current;
        _pos = new Vector2[moments.Count];
        _children = new List<int>[moments.Count];
        for (int i = 0; i < moments.Count; i++)
        {
            _children[i] = [];
            int parent = moments[i].Parent;
            if (parent < 0) continue;
            _children[parent].Add(i);
            _pos[i].X = _pos[parent].X + Space.X;
        }
        // 非递归，长局连续回溯也不会消耗调用栈。先按树序分配叶子，再自底向上对齐。
        var stack = new Stack<int>();
        stack.Push(0);
        Routes = 0;
        while (stack.TryPop(out int n))
        {
            var list = _children[n];
            if (list.Count == 0) _pos[n].Y = Routes++ * Space.Y;
            for (int j=list.Count-1; j>=0; j--) stack.Push(list[j]);
        }
        for (int i = moments.Count-1; i >= 0; i--)
            if (_children[i] is { Count: >0 } kids)
                _pos[i].Y = (_pos[kids[0]].Y + _pos[kids[^1]].Y)*.5f;
        _bounds = new(-Frame*.5f, new Vector2(_pos.Max(p => p.X), (Routes-1)*Space.Y) + Frame);
        Path(_current, current);
        Select(current);
    }

    private void Path(HashSet<int> path, int index)
    {
        path.Clear();
        for (int i=index; i>=0; i=Moments[i].Parent) path.Add(i);
    }

    private void Select(int index)
    {
        SelectedIndex = index;
        Path(_preview,index);
        Selected?.Invoke(index);
        QueueRedraw();
    }

    internal void OpenAtCurrent()
    {
        if (Size.X < 100 || Size.Y < 100) return;
        FitAll();
        if (Zoom < .74f) LocateCurrent();
        _opening = false;
        GrabFocus();
    }

    public Vector2 NodeCenter(int index) => _pan + _pos[index]*Zoom;
    public void FitAll()
    {
        _overview = true;
        Zoom = Mathf.Clamp(Mathf.Min((Size.X-86)/_bounds.Size.X, (Size.Y-96)/_bounds.Size.Y), .015f, Moments.Count==1 ? 1.8f : 1.34f);
        _pan = ((Size - _bounds.Size*Zoom)*.5f - _bounds.Position*Zoom).Round();
        Changed();
    }

    public void CenterOn(int index)
    {
        _overview = false;
        _pan = (Size*.5f - _pos[index]*Zoom).Round();
        Changed();
    }

    internal void LocateCurrent()
    {
        Select(CurrentIndex);
        Zoom = 1;
        CenterOn(CurrentIndex);
        if (Moments[CurrentIndex].Parent >= 0) _pan.X += Size.X*.22f;
    }

    internal void LocateNode(int index)
    {
        Select(index);
        Zoom = 1;
        CenterOn(index);
    }

    private void Changed()
    {
        ZoomChanged?.Invoke(Zoom);
        QueueRedraw();
    }

    internal void ScaleAt(Vector2 anchor, float steps)
    {
        _overview = false;
        float next = Mathf.Clamp(Zoom * Mathf.Pow(Step,steps), .015f, 2.4f);
        _pan = anchor + (_pan-anchor) * (next / Zoom);
        Zoom = next;
        Changed();
    }

    private int Hit(Vector2 point)
    {
        Vector2 p = (point-_pan)/Zoom;
        for (int i = _pos.Length-1; i>=0; i--)
            if (new Rect2(_pos[i]-Frame*.5f,Frame).HasPoint(p)) return i;
        return -1;
    }

    private void Hover(int index)
    {
        MouseDefaultCursorShape = _drag ? CursorShape.Drag : index < 0 ? CursorShape.Move : CursorShape.PointingHand;
        if (_hover == index) return;
        _hover = index;
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (Moments.Count == 0) return;
        if (e is InputEventMouseMotion motion)
        {
            if (_button != MouseButton.None && (_drag || motion.Position.DistanceTo(_start) > 5))
            {
                _overview = false;
                _drag = true;
                _pan = _origin + motion.Position - _start;
                QueueRedraw();
            }
            Hover(_drag ? -1 : Hit(motion.Position));
        }
        if (e is InputEventMouseButton mouse)
        {
            if (mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if (mouse.Pressed) ScaleAt(mouse.Position, (mouse.ButtonIndex == MouseButton.WheelUp ? 1 : -1) *
                    (mouse.Factor > 0 ? mouse.Factor : 1));
                AcceptEvent();
                return;
            }
            if (mouse.ButtonIndex is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right)) return;
            if (mouse.Pressed)
            {
                GrabFocus();
                _button = mouse.ButtonIndex;
                _start = mouse.Position;
                _origin = _pan;
                _drag = false;
                int i = Hit(mouse.Position);
                if (mouse.DoubleClick && _button == MouseButton.Left && i>=0)
                {
                    Select(i);
                    Zoom = 1.15f;
                    CenterOn(i);
                    _button = MouseButton.None;
                }
            }
            else if (mouse.ButtonIndex == _button)
            {
                int hit = Hit(mouse.Position);
                if (!_drag && _button == MouseButton.Left && hit >= 0 && Hit(_start) == hit) Select(hit);
                _button = MouseButton.None;
                _drag = false;
                Hover(hit);
            }
            AcceptEvent();
        }
        if (e is InputEventMagnifyGesture pinch && pinch.Factor > 0)
        {
            ScaleAt(pinch.Position, Mathf.Log(pinch.Factor)/Mathf.Log(Step));
            AcceptEvent();
        }
        if (e is InputEventPanGesture pan)
        {
            _overview = false;
            _pan -= pan.Delta*30;
            QueueRedraw();
            AcceptEvent();
        }
        if (e is InputEventKey { Pressed:true } key)
        {
            int next = SelectedIndex, parent = Moments[next].Parent;
            switch (key.Keycode)
            {
                case Key.Escape: GetWindow().EmitSignal(Window.SignalName.CloseRequested); break;
                case Key.Home: FitAll(); break;
                case Key.End: LocateCurrent(); break;
                case Key.Left: if (parent >= 0) next = parent; break;
                case Key.Right: if (_children[next].Count > 0) next = _children[next][0]; break;
                case Key.Up: case Key.Down:
                    if (parent < 0) return;
                    var siblings = _children[parent];
                    int pos = siblings.IndexOf(next);
                    next = siblings[Math.Clamp(pos + (key.Keycode == Key.Up ? -1 : 1),0,siblings.Count-1)];
                    break;
                case Key.Equal: case Key.Plus: case Key.KpAdd: ScaleAt(Size*.5f,1); break;
                case Key.Minus: case Key.KpSubtract: ScaleAt(Size*.5f,-1); break;
                default: return;
            }
            if (next != SelectedIndex) { Select(next); CenterOn(next); }
            AcceptEvent();
        }
    }

    private Color LineColor(int i) => _current.Contains(i) ? Teal : _preview.Contains(i) ? Gold : Quiet;

    public override void _Draw()
    {
        DrawRect(new(Vector2.Zero,Size),new Color("0b1526"));
        for (float x=(_pan.X % 32); x<Size.X; x+=32)
            for (float y=(_pan.Y % 32); y<Size.Y; y+=32)
                DrawRect(new(x,y,2,2),new Color("1e2d43"));
        if (_pos.Length == 0) return;
        DrawSetTransform(_pan,0,Vector2.One*Zoom);
        var visible = new Rect2(-_pan/Zoom,Size/Zoom).Grow(60);
        // 先铺所有支线，再点亮选中与当前路线。折点仅占用两列之间的留白。
        for (int pass = 0; pass < 3; pass++)
            for (int i=1; i<_pos.Length; i++)
            {
                int layer = _current.Contains(i) ? 2 : _preview.Contains(i) ? 1 : 0;
                if (layer != pass) continue;
                var start = _pos[Moments[i].Parent] + Vector2.Right*(Frame.X*.5f);
                var end = _pos[i] - Vector2.Right*(Frame.X*.5f+6);
                if (new Rect2(start,end-start).Abs().Grow(12).Intersects(visible))
                    Arrow(start,end,LineColor(i),layer > 0);
            }
        for (int i = 0; i<_pos.Length; i++)
        {
            var r = new Rect2(_pos[i]-Frame*.5f,Frame);
            if (r.Intersects(visible)) DrawMoment(i,r);
        }
        DrawSetTransform(Vector2.Zero);
        if (Moments.Count == 1 && Zoom >= .65f)
        {
            Vector2 center = NodeCenter(0);
            Text(this,"每次出牌都会留下画格。回溯后换个打法，就能看到分岔。",
                new Rect2(center.X-309,center.Y+Frame.Y*Zoom*.5f+22,618,34),19,Soft,HorizontalAlignment.Center);
        }
    }

    private void Arrow(Vector2 a, Vector2 b, Color color, bool active)
    {
        float x = a.X + (b.X-a.X)*.46f, bend = (b.Y-a.Y) > 0 ? 10 : -10;
        float width = (active ? 5 : 3) / Mathf.Clamp(Zoom*2,.5f,1);
        Vector2[] route = Mathf.IsEqualApprox(a.Y,b.Y) ? [a,b-Vector2.Right*10] :
            [a, new(x-10,a.Y),new(x,a.Y+bend),new(x,b.Y-bend),new(x+10,b.Y),b-Vector2.Right*10];
        DrawPolyline(route,color,width,true);
        DrawColoredPolygon([b,b-new Vector2(19,11),b-new Vector2(15,0),b-new Vector2(19,-11)],color);
    }

    private void DrawMoment(int i, Rect2 r)
    {
        var m = Moments[i];
        var o = r.Position;
        Rect2 R(float x,float y,float w,float h) => new(o+new Vector2(x,y),new Vector2(w,h));
        bool selected = i==SelectedIndex, current = i==CurrentIndex, over = i==_hover;
        bool ending = m.Outcome != BattleOutcome.Playing;
        var accent = current ? Teal : selected ? Gold : over ? Cream : LineColor(i);
        DrawRect(new(r.Position+new Vector2(5,7),r.Size),new Color("030915ba"));
        if (selected || current) DrawRect(r.Grow(8),new Color(accent,.15f));
        DrawRect(r.Grow(selected || current || over ? 4 : 2),accent);
        DrawRect(r,new Color(selected ? "253044" : "152339"));
        var image = R(0,0,Frame.X,122);
        Art.Background(this,image,new Color("9698ae"), m.Act);
        var cards = m.CardIds;
        var actors = m.FocusIds.Length == 0 ?
            m.Save.PlayerSlots.Where(u => u is { Hp:>0 }).Select(u => u!.DefinitionId).ToArray() : m.FocusIds;
        if (cards.Length > 0)
        {
            float panel = cards.Length == 1 ? 92 : 134;
            Art.Strip(this,R(panel,0,Frame.X-panel,122),actors);
            DrawRect(R(0,0,panel,122),new Color("070f21b8"));
            float cell = panel/cards.Length;
            for (int k = 0; k < cards.Length; k++)
                Art.Cards.Draw(this,cards[k], R(3+k*cell,5,cell-6,112));
        }
        else Art.Strip(this,image,actors);
        DrawLine(o+Vector2.Down*122,o+new Vector2(Frame.X,122),accent,2);
        string kind = ending ? (m.Outcome == BattleOutcome.PlayerVictory ? "胜利" : "失守") : m.Kind;
        Color tag = ending ? Gold : m.Kind is "敌袭" or "普攻" ? Red : m.Kind is "盖伏" or "技能" ? new("c1acff") : Teal;
        if (Zoom < .57f)
        {
            Text(this,ending ? m.Route : m.Title,R(5,124,258,72),37,Cream,HorizontalAlignment.Center);
        }
        else
        {
            Tag(this,kind,R(10,132,58,26),tag,17);
            Text(this,m.Title,R(75,129,182,31),23,Cream);
            Text(this,m.Effect,R(12,161,245,29),19,new Color("d1deef"));
        }
        var mark = m.IsTest ? current ? "当前测试" : "测试" : current ? "当前" : selected ? "预览" : "";
        if (mark.Length > 0)
            Tag(this,mark,R(-4,-28,74,28),accent,18);
        if (Zoom >= .57f)
        {
            var stamp = R(198,0,70,25);
            DrawRect(stamp,new Color("0a1424ea"));
            Text(this,$"{m.Act}战·{m.Save.Turn}轮",stamp,16,Cream,HorizontalAlignment.Center);
        }
    }
}
