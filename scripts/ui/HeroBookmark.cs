using Godot;

// Keep HeroBag as the actual button and the reserve grid in its ScrollContainer.
// Only this ink-and-paper face moves; scrolling, focus and drag sources stay native.
public partial class HeroBookmark : Control
{
    private const int Width = 200, Height = 44;
    private static readonly Color Ink = BattleDecoration.Ink, Mint = BattleDecoration.Ally,
        Paper = new("f8dfaa"), Fold = new("c4804d"), Muted = AcademyStyle.Muted;

    private Button _tab = null!;
    private ScrollContainer _roster = null!;
    private Font _display = null!;
    private Tween? _pull;
    private float _amount;
    private int _count;
    private bool _available, _blocked;
    // Two 68px portraits per row, a 4px gutter and 12px of panel margins.
    private int RosterHeight => _count > 2 ? 152 : 80;
    public bool Expanded { get; private set; }

    public static HeroBookmark Attach(Button tab, GridContainer list)
    {
        var view = new HeroBookmark
        {
            Name = "HeroBookmark", MouseFilter = MouseFilterEnum.Ignore,
            TextureFilter = TextureFilterEnum.Nearest,
            _tab = tab, _roster = list.GetParent<ScrollContainer>()
        };
        tab.AddChild(view);
        view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        view.Configure(list);
        return view;
    }

    private void Configure(GridContainer list)
    {
        _display = new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = .6f };
        _tab.CustomMinimumSize = new(Width, Height);
        _tab.SelfModulate = Colors.Transparent;
        _tab.ClipText = true;
        _tab.MouseDefaultCursorShape = CursorShape.PointingHand;
        _tab.MouseEntered += Open;
        _tab.FocusEntered += QueueRedraw;
        _tab.FocusExited += QueueRedraw;
        GetWindow().MouseExited += Collapse;
        GetWindow().FocusExited += Collapse;
        Resized += QueueRedraw;
        list.Columns = 2;
        list.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        list.AddThemeConstantOverride("h_separation", 6);
        list.AddThemeConstantOverride("v_separation", 4);
        _roster.Hide();
        _roster.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        _roster.VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever;
        _roster.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(Ink, .95f), BorderWidthBottom = 3, BorderColor = Fold,
            ContentMarginTop = 5, ContentMarginBottom = 7, ContentMarginLeft = 3, ContentMarginRight = 3
        });
        SetProcessInput(false);
    }

    public void Refresh(int count, bool available, bool blocked)
    {
        _count = count;
        _available = available;
        _blocked = blocked;
        _tab.Text = $"待命英雄   {count}";
        _tab.MouseDefaultCursorShape = available && !blocked && !_tab.Disabled
            ? CursorShape.PointingHand : CursorShape.Arrow;
        _tab.TooltipText = available ? "" : "本回合暂无可部署的英雄";
        if (!available || blocked) Collapse();
        else if (Expanded) SetPull(_amount);
        QueueRedraw();
    }

    // A click often follows MouseEntered immediately. It must not toggle the drawer shut.
    public void Open()
    {
        if (Expanded || !_available || _blocked || _tab.Disabled || GetViewport().GuiIsDragging()) return;
        Expanded = true;
        SetProcessInput(true);
        SetPull(_amount);
        _roster.ScrollVertical = 0;
        _roster.Show();
        AnimatePull(1);
    }

    public void Collapse()
    {
        if (!Expanded) return;
        Expanded = false;
        SetProcessInput(false);
        // SelectHero is called from inside _GetDragData. Let Godot finish taking
        // the button's instance ID before hiding its ancestors. Never free the source.
        Callable.From(HideRoster).CallDeferred();
        AnimatePull(0);
    }

    private void HideRoster()
    {
        if (!Expanded) _roster.Hide();
    }

    private void AnimatePull(float end)
    {
        _pull?.Kill();
        _pull = CreateTween().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        _pull.TweenMethod(Callable.From<float>(SetPull), _amount, end, .15);
    }

    private void SetPull(float amount)
    {
        _amount = amount;
        if (Expanded)
        {
            _roster.CustomMinimumSize = new(Width, Mathf.Round(RosterHeight * amount));
            _roster.VerticalScrollMode = _count > 4 && Mathf.IsEqualApprox(amount, 1)
                ? ScrollContainer.ScrollMode.Auto : ScrollContainer.ScrollMode.ShowNever;
        }
        QueueRedraw();
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventMouse mouse) return;
        // The native drag threshold may be crossed during this very motion.
        if (mouse is InputEventMouseMotion && mouse.ButtonMask.HasFlag(MouseButtonMask.Left)) return;
        var point = GetCanvasTransform().AffineInverse() * mouse.Position;
        // Include the gutter between siblings even while the scroll clip is opening.
        var area = _tab.GetGlobalRect().Merge(_roster.GetGlobalRect());
        area.Size = new(area.Size.X, Mathf.Max(area.Size.Y, _tab.Size.Y + RosterHeight
            + _tab.GetParent<VBoxContainer>().GetThemeConstant("separation")));
        if (!area.Grow(3).HasPoint(point)) Collapse();
    }

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var active = _available && !_blocked && !_tab.Disabled;
        var accent = active ? Mint : Muted;
        var fold = active ? Fold : new Color("75859c");
        var edge = Expanded ? accent : fold;
        var pull = Mathf.Round(8 * _amount);
        DrawSetTransform(new Vector2(pull - 8, 0), 0, Size / new Vector2(Width, Height));
        // A swallowtail cut into the kraft cover, with a darker folded lower edge.
        DrawColoredPolygon([new(1,5),new(201,1),new(188,23),new(199,43),new(0,44)],Ink);
        DrawColoredPolygon([new(3,6),new(196,3),new(184,23),new(194,40),new(2,42)],edge);
        DrawColoredPolygon([new(3,6),new(192,4),new(177,21),new(187,35),new(2,37)],active ? Paper : Muted);
        DrawColoredPolygon([new(174,22),new(192,4),new(184,23),new(194,40)],fold);
        DrawColoredPolygon([new(10,1),new(43,1),new(39,44),new(25,36),new(7,45)],Ink);
        DrawColoredPolygon([new(13,4),new(40,4),new(37,39),new(25,32),new(10,40)],accent);
        DrawColoredPolygon([new(26,8),new(29,16),new(36,19),new(28,21),new(24,30),
            new(21,22),new(14,19),new(23,16)],Ink);
        DrawString(_display, new(47,28), "待命英雄", HorizontalAlignment.Left, -1, 19, Ink);
        DrawColoredPolygon([new(133,7),new(169,7),new(165,34),new(129,34)],Ink);
        DrawString(_display, new(130,28), _count.ToString(), HorizontalAlignment.Center, 38, 20, accent);
        if (active && _tab.HasFocus(true))
            DrawPolyline([new(9,4),new(199,2),new(187,23),new(197,42),new(9,43),new(9,4)], AcademyStyle.Gold, 2, true);
        if (Expanded)
            DrawColoredPolygon([new(76,39),new(113,39),new(94,48)],accent);
    }
}
