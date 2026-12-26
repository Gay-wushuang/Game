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
    private bool _faceDown;
    private bool _visualHovered, _visualSelected, _lastDisabled;
    public void Setup(CardInstance value, bool showBack = false, bool small = false)
    {
        Card = value;
        _faceDown = showBack;
        CustomMinimumSize = NativeSize;
        SizeFlagsHorizontal = showBack ? SizeFlags.ExpandFill : SizeFlags.ShrinkCenter;
        SizeFlagsVertical = showBack ? SizeFlags.ExpandFill : SizeFlags.ShrinkCenter;
        foreach (var child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        Flat = true;
        Text = "";
        Disabled = !showBack && !Card.CanPlay;
        if (showBack)
        {
            TooltipText = "敌方手牌";
            var back = CreateBackTexture();
            AddChild(back);
            back.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        else
        {
            ClearActionPreview();
            var visual = CreateVisual();
            AddChild(visual);
            CenterVisual(visual);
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
        Pressed += () => { if (!_faceDown) CardChosen?.Invoke(Card); };
        GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
                RequestDetail();
        };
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
        if (_faceDown || Disabled) return default;
        SetDragPreview(CreateVisual());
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
        TooltipText = Card.CanPlay ? "左键选择并预览卡牌" : $"冷却剩余 {Card.CooldownRemaining} 回合，暂时不能打出";
    }

    private CardVisual CreateVisual()
    {
        var fileName = Card.Definition.id.ToString();
        if (fileName.StartsWith("card_", System.StringComparison.Ordinal)) fileName = fileName[5..];
        var path = $"res://scenes/ui/cards/cards/{fileName}.tscn";
        if (!ResourceLoader.Exists(path, "PackedScene")) path = "res://scenes/components/card_visual.tscn";
        var visual = GD.Load<PackedScene>(path).Instantiate<CardVisual>();
        visual.Bind(Card);
        return visual;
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
