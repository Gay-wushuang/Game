using Godot;

// The landscape is continuous under the HUD, the angled gutter and all portraits.
public partial class BattleDecoration : Control
{
    public static readonly Color Ink = AcademyStyle.Ink, Paper = AcademyStyle.Paper,
        Ally = AcademyStyle.Mint, Foe = AcademyStyle.Coral;
    public static float Rise(float rowHeight) => rowHeight * .103f;
    public const float Gutter = 16f;
    private Control _field = null!;
    private Control _hud = null!;
    private TextureRect _landscape = null!;
    private HandFan _hand = null!;
    private Tween? _intro;
    private float _cut, _shade;

    public void Setup(Control battlefield, Control hud, TextureRect landscape, HandFan hand)
    {
        _field = battlefield;
        _hud = hud;
        _landscape = landscape;
        _hand = hand;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _field.ItemRectChanged += QueueRedraw;
        Resized += QueueRedraw;
        Present(0);
    }

    public void Open()
    {
        _intro = CreateTween();
        _intro.TweenInterval(SceneRouter.Instance.IsTransitioning ? .68 : .34);
        _intro.TweenMethod(Callable.From<float>(Present), 0f, 1f, 1.0);
    }

    public void Skip()
    {
        if (_cut >= 1 && _hand.DealProgress >= 1) return;
        _intro?.Kill();
        Present(1);
    }

    private void Present(float t)
    {
        _cut = Mathf.Ease(Mathf.Clamp(t / .36f, 0, 1), -2.4f);
        _shade = Mathf.SmoothStep(.12f, .58f, t);
        _landscape.PivotOffset = _landscape.Size / 2;
        _landscape.Scale = Vector2.One * (1 + .085f * Mathf.Ease(t, .32f));
        _hud.Modulate = new Color(Colors.White, Mathf.SmoothStep(.26f, .62f, t));
        _hand.DealProgress = Mathf.Clamp((t - .46f) / .54f, 0, 1);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_cut <= 0 || Size.X <= 0 || _field.Size.Y <= 0) return;
        var w = Size.X;
        var h = Size.Y;
        float center = _field.GlobalPosition.Y - GlobalPosition.Y + _field.Size.Y / 2;
        float rise = Rise(_field.Size.Y / 2);
        var clear = new Color(Ink, 0);
        Color Tint(string color, float alpha) => new(new Color(color), alpha * _shade);
        void Fade(float y0, float y1, Color a, Color b) =>
            DrawPolygon([new(0,y0),new(w,y0),new(w,y1),new(0,y1)], [a,a,b,b]);
        Fade(0, h*.21f, Tint("11152b",.42f), clear);
        // 下沿的渐变跟随手牌，叠在角色与背景之上。
        foreach (var left in new[]{true,false})
        {
            var x = left ? 0 : w;
            var tip = x + (left ? 1 : -1) * w * .28f;
            var shade = Tint("081426",left ? .6f : .43f);
            DrawPolygon([new(x,0),new(tip,0),new(tip,h),new(x,h)], [shade,clear,clear,shade]);
        }

        var from = new Vector2(-2,center+rise);
        var to = from.Lerp(new(w+2,center-rise),_cut);
        DrawLine(from,to,Ink,Gutter+7,true);
        DrawLine(from,to,Paper,Gutter,true);
    }

    public static void AddHandShade(Control battlefield)
    {
        var shade = new TextureRect
        {
            Name = "HandShade", MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            TextureFilter = TextureFilterEnum.Linear,
            Texture = new GradientTexture2D
            {
                Width = 1, Height = 512, FillFrom = Vector2.Zero, FillTo = Vector2.Down,
                Gradient = new Gradient
                {
                    Offsets = [0, .32f, .62f, 1],
                    Colors = [new Color("10163100"), new Color("0c162817"), new Color("0a112470"), new Color("050b1df5")]
                }
            }
        };
        var center = battlefield.GetParent<Control>();
        center.AddChild(shade);
        center.MoveChild(shade, battlefield.GetIndex() + 1);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        shade.AnchorTop = .61f;
    }

    public static StyleBoxFlat Panel(Color color, int padding = 8)
    {
        var style = new StyleBoxFlat { BgColor = color };
        style.SetContentMarginAll(padding);
        return style;
    }

    public static void ButtonStyle(Button button, string icon, bool primary = false)
    {
        var accent = icon switch
        {
            "draw" => Ally, "deck" => AcademyStyle.Gold, "discard" => AcademyStyle.Muted,
            _ => primary ? Ally : Paper
        };
        AcademyStyle.Button(button, compact: true, hud: true, accent: accent, light: icon == "settings");
        if (icon.Length > 0) AcademyStyle.Icon(button, icon, AcademyStyle.HudIcon);
    }
}
