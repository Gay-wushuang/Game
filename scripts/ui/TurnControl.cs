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
    private ShaderMaterial _ringMaterial = null!;
    private TextureRect _suggestedOverlay = null!;
    private TextureRect _baseTexture = null!;
    private static readonly Color ActiveBlue = new("32c8f2");
    private static readonly Color SuggestedGold = new("f3c567");

    public override void _Ready()
    {
        _actionPoints = GetNode<Label>("%ActionPoints");
        _button = GetNode<Button>("%EndTurnButton");
        var lightLayer = GetNode<TextureRect>("%ApLightLayer");
        _ringMaterial = (ShaderMaterial)lightLayer.Material.Duplicate();
        lightLayer.Material = _ringMaterial;
        _suggestedOverlay = GetNode<TextureRect>("%SuggestedOverlay");
        _baseTexture = GetNode<TextureRect>("BaseTexture");
        var transparent = new StyleBoxEmpty();
        foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            _button.AddThemeStyleboxOverride(state, transparent);
        SetProcess(true);
        UpdateVisuals();
    }

    public override void _Process(double delta)
    {
        var pressed = !_button.Disabled && _button.IsPressed();
        var canSuggest = Suggested && !_button.Disabled && !pressed;
        var pulse = canSuggest ? .5f + Mathf.Sin((float)Time.GetTicksMsec() * .0025f) * .5f : 0f;
        _ringMaterial.SetShaderParameter("pulse", pulse);
        _ringMaterial.SetShaderParameter("active_color", canSuggest ? ActiveBlue.Lerp(SuggestedGold, .12f + pulse * .16f) : ActiveBlue);
        _suggestedOverlay.Visible = canSuggest;
        _suggestedOverlay.Modulate = new Color(1.5f, .9f, .32f, canSuggest ? .08f + pulse * .16f : 0f);
        _baseTexture.SelfModulate = _button.Disabled ? new Color(.78f, .79f, .82f) : pressed ? new Color(.78f, .84f, .9f)
            : !canSuggest && _button.IsHovered() ? new Color(1.1f, 1.1f, 1.1f) : Colors.White;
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

    private void UpdateVisuals()
    {
        _actionPoints.Text = $"AP {Current}/{Maximum}";
        _ringMaterial.SetShaderParameter("progress", LitSegments / (float)SegmentCount);
        _ringMaterial.SetShaderParameter("disabled", _button.Disabled);
        _suggestedOverlay.Visible = Suggested && !_button.Disabled;
        Modulate = _button.Disabled ? new Color(.62f, .65f, .68f, .72f) : Colors.White;
    }
}
