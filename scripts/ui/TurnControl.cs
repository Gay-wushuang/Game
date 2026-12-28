using Godot;

public partial class TurnControl : Control
{
    public const int SegmentCount = 16;
    public int Current { get; private set; } = BattleState.DefaultActionPoints;
    public int Maximum { get; private set; } = BattleState.DefaultActionPoints;
    public bool Suggested { get; private set; }
    public int LitSegments { get; private set; } = SegmentCount;
    private Label _actionPoints = null!;
    private Button _button = null!;
    private Control _suggestedOverlay = null!;
    private Tween? _pulse;
    private bool _deploying;
    private bool _openingQuiet;
    private bool Highlighted => !_button.Disabled && (_button.IsHovered() || _button.HasFocus(true));
    private float FaceLift => _button.IsPressed() ? 3 : Highlighted ? -4 : 0;
    private static readonly Vector2 DesignSize = new(304, 172);
    private static readonly Vector2[] ActionFace =
        [new(32,81), new(277,69), new(244,130), new(13,141), new(32,112), new(-1,111), new(48,96), new(18,95)];

    public override void _Ready()
    {
        _actionPoints = GetNode<Label>("%ActionPoints");
        _button = GetNode<Button>("%EndTurnButton");
        _suggestedOverlay = GetNode<Control>("%SuggestedOverlay");
        _suggestedOverlay.Draw += DrawSuggestion;
        // Keep the real button and label for keyboard focus, input and accessible text.
        _actionPoints.AnchorLeft = .51f;
        _actionPoints.AnchorRight = .88f;
        _actionPoints.OffsetLeft = _actionPoints.OffsetRight = 0;
        _actionPoints.AddThemeFontOverride("font", new FontVariation
        {
            BaseFont = _actionPoints.GetThemeFont("font"), VariationEmbolden = .55f
        });
        _button.AddThemeFontOverride("font", new FontVariation
        {
            BaseFont = _button.GetThemeFont("font"),
            VariationTransform = new Transform2D(1, 0, .16f, 1, 0, 0)
        });
        var transparent = new StyleBoxEmpty();
        foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            _button.AddThemeStyleboxOverride(state, transparent);
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
            _button.AddThemeColorOverride(color, BattleDecoration.Ink);
        Resized += FitCaptions;
        FitCaptions();
        _button.MouseEntered += RedrawFace;
        _button.MouseExited += RedrawFace;
        _button.FocusEntered += RedrawFace;
        _button.FocusExited += RedrawFace;
        _button.ButtonDown += UpdateVisuals;
        _button.ButtonUp += UpdateVisuals;
        _button.ItemRectChanged += RedrawFace;
        UpdateVisuals();
    }

    private void RedrawFace()
    {
        QueueRedraw();
        _suggestedOverlay.QueueRedraw();
    }

    private void FitActionPoints()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var scale = Size / DesignSize;
        var size = Mathf.RoundToInt(26 * Mathf.Min(scale.X, scale.Y));
        var available = Size.X * (_actionPoints.AnchorRight - _actionPoints.AnchorLeft) - 2;
        var font = _actionPoints.GetThemeFont("font");
        while (size > 16 && font.GetStringSize(_actionPoints.Text, fontSize: size).X > available)
            size--;
        _actionPoints.AddThemeFontSizeOverride("font_size", size);
    }

    private void FitCaptions()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var scale = Size / DesignSize;
        var typeScale = Mathf.Min(scale.X, scale.Y);
        FitActionPoints();
        _actionPoints.OffsetBottom = Mathf.Min(_button.Position.Y, Mathf.Round(60 * scale.Y));
        _button.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(36 * typeScale));
        var padding = _button.GetThemeStylebox("normal");
        padding.ContentMarginRight = Mathf.Round(29 * scale.X);
        padding.ContentMarginBottom = Mathf.Max(0, Mathf.Round(_button.Position.Y + Size.Y - 222 * scale.Y));
        RedrawFace();
    }

    private Transform2D ArtTransform(float lift = 0) =>
        new Transform2D(-.043f, new Vector2(0, 13 + lift)).Scaled(Size / DesignSize);

    public override void _Draw()
    {
        if (_button == null || Size.X <= 0 || Size.Y <= 0) return;
        var ink = BattleDecoration.Ink;
        var paper = BattleDecoration.Paper;
        var mint = _button.Disabled ? AcademyStyle.Muted : BattleDecoration.Ally;
        var hot = Highlighted;
        var pressed = _button.IsPressed();
        var restingFace = _openingQuiet ? new Color("a9c2c6") : mint;
        var tone = _button.Disabled ? mint : pressed ? new Color("24baa8") : hot ? paper : restingFace;
        var shade = _button.Disabled ? new Color("718498") : hot ? new Color("eed9b5")
            : _openingQuiet ? new Color("82a2a5") : new Color("18c7b2");

        DrawSetTransformMatrix(ArtTransform());
        DrawColoredPolygon([new(42,5), new(278,1), new(272,14), new(297,13), new(263,69),
            new(21,72), new(31,52), new(13,57)], ink);
        DrawColoredPolygon([new(71,13), new(82,13), new(73,26), new(82,26), new(62,46),
            new(67,33), new(58,33)], mint);
        var font = _actionPoints.GetThemeFont("font");
        var baseline = 29 + font.GetAscent(21) - font.GetHeight(21) / 2;
        DrawString(font, new(88, baseline), "行动点", HorizontalAlignment.Left, -1, 21, paper);

        const float step = 210f / SegmentCount;
        for (var i = 0; i < SegmentCount; i++)
        {
            var start = new Vector2(54 + i * step, 48);
            var end = start + Vector2.Right * (step - 2);
            var slant = new Vector2(-4, 9);
            DrawColoredPolygon([start, end, end + slant, start + slant], i < LitSegments ? mint : new Color("45566e"));
        }

        // The speed lines can overhang the left edge. Only the face is interactive.
        DrawSetTransformMatrix(ArtTransform(FaceLift));
        DrawColoredPolygon([new(-63,86), new(31,72), new(28,60), new(66,68), new(300,57),
            new(267,116), new(306,103), new(252,132), new(263,150), new(59,158), new(38,165),
            new(31,153), new(-53,161), new(4,137), new(-76,137), new(-7,109), new(-29,105), new(44,88)], ink);
        DrawColoredPolygon([new(-10,86), new(30,68), new(288,61), new(253,135), new(9,150),
            new(21,129), new(-28,133), new(2,113), new(-42,111), new(5,98)], hot ? mint : paper);
        DrawColoredPolygon([new(5,85), new(41,71), new(284,64), new(248,134), new(16,146),
            new(33,120), new(-30,132), new(23,105), new(-17,109), new(49,88)], ink);
        DrawColoredPolygon(ActionFace, tone);
        DrawColoredPolygon([new(18,133), new(158,122), new(261,99), new(244,130), new(13,141)], shade);
        if (!_button.Disabled)
        {
            DrawColoredPolygon([new(44,80), new(258,70), new(84,82), new(30,90)], Colors.White);
            DrawHalftone(new(265,75), -1, 10);
            DrawHalftone(new(29,133), 1, 3);
            if (_button.HasFocus(true))
                DrawPolyline([.. ActionFace, ActionFace[0]], AcademyStyle.Gold, 3, true);
        }
        for (var x = 216; x <= 230; x += 14)
        {
            DrawColoredPolygon([new(x,88), new(x+9,88), new(x+18,103), new(x+3,118),
                new(x-6,118), new(x+9,103)], ink);
        }
        DrawColoredPolygon([new(-94,147), new(32,141), new(-15,148)], mint);
        DrawColoredPolygon([new(55,154), new(227,145), new(109,155)], mint);
    }

    private void DrawHalftone(Vector2 start, int direction, int rows)
    {
        var tint = new Color(BattleDecoration.Ink, .29f);
        for (var row = 0; row < rows; row++)
        for (var col = 0; col < 10; col++)
        {
            var radius = 2.1f - col * .17f - row * .10f;
            if (radius < .7f) break;
            var p = start + new Vector2(direction * (6 * col + 3 * (row & 1)), -6 * direction * row);
            if (p.X + p.Y * .54f < 311) DrawCircle(p, radius, tint);
        }
    }

    private void DrawSuggestion()
    {
        _suggestedOverlay.DrawSetTransformMatrix(ArtTransform(FaceLift));
        _suggestedOverlay.DrawColoredPolygon(ActionFace, new Color(BattleDecoration.Paper, .28f));
        _suggestedOverlay.DrawPolyline([.. ActionFace, ActionFace[0]], BattleDecoration.Paper, 5, true);
    }

    public void SetActionPoints(int current, int maximum, bool suggested)
    {
        Current = current;
        Maximum = Mathf.Max(1, maximum);
        Suggested = suggested;
        LitSegments = Mathf.Clamp(Mathf.RoundToInt(SegmentCount * Mathf.Clamp((float)Current / Maximum, 0f, 1f)), 0, SegmentCount);
        if (IsNodeReady()) UpdateVisuals();
    }

    public void SetDisabled(bool disabled)
    {
        _button.Disabled = disabled;
        if (IsNodeReady()) UpdateVisuals();
    }

    public void SetDeploying(bool active)
    {
        if (_deploying == active) return;
        _deploying = active;
        UpdateVisuals();
    }

    internal void SetOpeningQuiet(bool quiet)
    {
        if (_openingQuiet == quiet) return;
        _openingQuiet = quiet;
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        _actionPoints.Text = $"AP {Current}/{Maximum}";
        FitActionPoints();
        _actionPoints.AddThemeColorOverride("font_color", Current > 0 ? BattleDecoration.Paper : BattleDecoration.Foe);
        _button.MouseDefaultCursorShape = _button.Disabled ? CursorShape.Arrow : CursorShape.PointingHand;
        Modulate = _button.Disabled ? new Color(Colors.White, .84f)
            : _deploying ? new Color(.66f,.74f,.8f,.68f) : Colors.White;
        RedrawFace();

        var suggest = Suggested && !_openingQuiet && !_deploying && !_button.Disabled && !_button.IsPressed();
        _suggestedOverlay.Visible = suggest;
        if (!suggest)
        {
            _pulse?.Kill();
            _pulse = null;
            return;
        }
        if (_pulse != null) return;
        _suggestedOverlay.Modulate = new Color(Colors.White, .04f);
        _pulse = CreateTween().SetLoops().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _pulse.TweenProperty(_suggestedOverlay, "modulate:a", .42f, 1.15);
        _pulse.TweenProperty(_suggestedOverlay, "modulate:a", .04f, 1.15);
    }
}
