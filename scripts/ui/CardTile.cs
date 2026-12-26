using Godot;

public partial class CardTile : Button
{
    public static readonly Vector2 NativeSize = CardVisual.NativeSize;
    public event System.Action<CardInstance>? CardChosen;
    public event System.Action<CardInstance>? DetailRequested;
    public CardInstance Card { get; private set; } = null!;
    public static string CostText(CardInstance card) =>
        card.RuntimeCostOverride < 0 && card.Definition.cost_mode is "VARIABLE_AP" or "ALL_CURRENT" or "MAX_AP"
            ? "X" : card.CurrentCost().ToString();
    public bool FaceDown => _faceDown;
    private bool _faceDown; private string _baseText = "";
    private bool _visualHovered, _visualSelected, _lastDisabled;
    public void Setup(CardInstance value, bool showBack = false, bool small = false)
    {
        Card = value;
        _faceDown = showBack;
        CustomMinimumSize = NativeSize;
        SizeFlagsHorizontal = showBack ? SizeFlags.ExpandFill : SizeFlags.ShrinkCenter;
        SizeFlagsVertical = showBack ? SizeFlags.ExpandFill : SizeFlags.ShrinkCenter;
        foreach (var child in GetChildren()) child.QueueFree();
        Flat = false;
        ClipText = true; TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        if (showBack)
        {
            Disabled = false;
            Text = "";
            TooltipText = "敌方手牌";
            var back = CreateBackTexture();
            AddChild(back);
            back.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        else
        {
            var kind = Card.Definition.card_kind == CardDefinition.CardKind.Passive ? "被动" : "主动";
            var cooldown = Card.CooldownRemaining > 0 ? $"\n冷却 {Card.CooldownRemaining}" : "";
            _baseText = $"AP {CostText(Card)}\n\n{Card.Definition.display_name}\n\n{kind}{cooldown}";
            Disabled = Card.CooldownRemaining > 0;
            TooltipText = Disabled ? $"冷却剩余 {Card.CooldownRemaining} 回合，暂时不能打出" : "左键选择并预览卡牌";
            if (LoadVisualScene(Card.Definition) is { } visualScene)
            {
                Text = "";
                Flat = true;
                var visual = visualScene.Instantiate<CardVisual>();
                AddChild(visual);
                CenterVisual(visual);
                visual.Bind(Card);
            }
            else
            {
                Text = "";
                AddCardLabel($"AP {CostText(Card)}", 16, 14, 160, 30, 20, new Color(.80f, .42f, .51f));
                AddCardLabel("◆", 16, 54, 160, 70, 38, new Color(.42f, .26f, .34f));
                AddCardLabel(Card.Definition.display_name, 10, 145, 172, 38, 20, new Color(.9f, .91f, .94f));
                AddCardLabel(kind + cooldown, 10, 188, 172, 42, 15, new Color(.62f, .69f, .75f));
                var cardStyle = new StyleBoxFlat { BgColor = new Color(.07f, .10f, .14f), BorderColor = new Color(.35f, .48f, .57f), BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2, CornerRadiusTopLeft = 7, CornerRadiusTopRight = 7, CornerRadiusBottomLeft = 7, CornerRadiusBottomRight = 7 };
                foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) AddThemeStyleboxOverride(state, cardStyle);
            }
        }
        UpdateVisualState();
        if (GetParent() is HandFan fan) fan.ArrangeCards();
    }
    public static TextureRect CreateBackTexture() => new()
    {
        Texture = GD.Load<Texture2D>("res://assets/art/cards/templates/card_back_common.png"),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = TextureFilterEnum.Nearest,
        MouseFilter = MouseFilterEnum.Ignore
    };

    public override void _Ready()
    {
        Pressed += () => CardChosen?.Invoke(Card);
        MouseEntered += () => { _visualHovered = true; UpdateVisualState(); };
        MouseExited += () => { _visualHovered = false; UpdateVisualState(); };
    }
    public override void _Process(double delta)
    {
        if (_lastDisabled != Disabled) UpdateVisualState();
    }
    public void SetSelectedVisual(bool selected) { _visualSelected = selected; UpdateVisualState(); }
    private void UpdateVisualState()
    {
        _lastDisabled = Disabled;
        foreach (var child in GetChildren())
            if (child is CardVisual visual) visual.SetVisualState(_visualHovered, _visualSelected, Disabled);
    }
    public void RequestDetail() { if (!_faceDown) DetailRequested?.Invoke(Card); }
    public override Variant _GetDragData(Vector2 atPosition)
    {
        if (_faceDown) return default;
        Control preview;
        if (LoadVisualScene(Card.Definition) is { } visualScene)
        {
            var visual = visualScene.Instantiate<CardVisual>();
            visual.Bind(Card);
            preview = visual;
        }
        else
        {
            preview = new Button { Text = _baseText };
        }
        preview.CustomMinimumSize = NativeSize;
        preview.MouseFilter = MouseFilterEnum.Ignore;
        preview.Rotation = 0;
        preview.Scale = Vector2.One;
        SetDragPreview(preview);
        Rotation = 0;
        ZIndex = 60;
        return GetInstanceId();
    }
    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd && GetParent() is HandFan fan) fan.ArrangeCards(true);
    }
    public void SetActionPreview(string target, string result)
    {
        // Action previews are displayed by the battlefield context UI. Keeping
        // this hook avoids coupling callers to the card visual implementation.
    }
    public void ClearActionPreview()
    {
        if (_faceDown) return;
        Text = HasFormalVisual() || GetChildCount() > 0 ? "" : _baseText;
        TooltipText = Disabled ? $"冷却剩余 {Card.CooldownRemaining} 回合，暂时不能打出" : "左键选择并预览卡牌";
    }
    private void AddCardLabel(string text, float x, float y, float width, float height, int fontSize, Color color)
    {
        var label = new Label { Text = text, Position = new Vector2(x, y), Size = new Vector2(width, height), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        AddChild(label);
    }

    private static PackedScene? LoadVisualScene(CardDefinition definition)
    {
        var fileName = definition.id.ToString();
        if (fileName.StartsWith("card_", System.StringComparison.Ordinal)) fileName = fileName[5..];
        var path = $"res://scenes/ui/cards/cards/{fileName}.tscn";
        return ResourceLoader.Exists(path, "PackedScene") ? GD.Load<PackedScene>(path) : null;
    }

    private bool HasFormalVisual()
    {
        foreach (var child in GetChildren()) if (child is CardVisual) return true;
        return false;
    }

    private static void CenterVisual(CardVisual visual)
    {
        visual.SetAnchorsPreset(LayoutPreset.Center);
        visual.OffsetLeft = -NativeSize.X / 2f;
        visual.OffsetTop = -NativeSize.Y / 2f;
        visual.OffsetRight = NativeSize.X / 2f;
        visual.OffsetBottom = NativeSize.Y / 2f;
    }
}
