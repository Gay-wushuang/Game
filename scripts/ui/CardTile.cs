using Godot;

public partial class CardTile : Button
{
    public static readonly Vector2 NativeSize = CardVisual.NativeSize;
    public event System.Action<CardInstance>? CardChosen;
    public event System.Action<CardInstance>? DetailRequested;
    public CardInstance Card { get; private set; } = null!;
    private static bool UsesVariableCost(CardInstance card) =>
        card.RuntimeCostOverride < 0 && card.Definition.cost_mode is "VARIABLE_AP" or "ALL_CURRENT" or "MAX_AP";
    public static string CostText(CardInstance card) => UsesVariableCost(card) ? "X" : card.CurrentCost().ToString();
    public bool FaceDown => _faceDown;
    private bool _faceDown;
    private bool _visualHovered, _visualSelected, _lastDisabled, _lastFocus;
    private int? _battleCost;
    private string? _battleCostText;
    private string _previewTarget = "", _previewResult = "";
    private CardVisual? _dragVisual;
    public void Setup(CardInstance value, bool showBack = false, bool small = false)
    {
        Card = value;
        _faceDown = showBack;
        _battleCost = null;
        _battleCostText = null;
        _previewTarget = _previewResult = "";
        _dragVisual = null;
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
        Texture = CardVisual.LoadArt("res://assets/art/cards/templates/card_back_common.png"),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = TextureFilterEnum.Nearest,
        MouseFilter = MouseFilterEnum.Ignore
    };

    public override void _Ready()
    {
        // The native focus style would be underneath the opaque poster.
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        Pressed += () => { if (!_faceDown) CardChosen?.Invoke(Card); };
        GuiInput += input =>
        {
            // 冷却牌保留禁用外观和拖拽拦截，只允许左键阅读详情。
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }
                && !_faceDown && Disabled && Card is { CanPlay: false })
                CardChosen?.Invoke(Card);
            else if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
                RequestDetail();
        };
        MouseEntered += () => { _visualHovered = true; UpdateVisualState(); };
        MouseExited += () => { _visualHovered = false; UpdateVisualState(); };
    }
    public override void _Process(double delta)
    {
        if (_lastDisabled != Disabled || _lastFocus != HasFocus(true)) UpdateVisualState();
    }
    public void SetSelectedVisual(bool selected) { _visualSelected = selected; UpdateVisualState(); }
    private void UpdateVisualState()
    {
        _lastDisabled = Disabled;
        _lastFocus = IsInsideTree() && HasFocus(true);
        if (GetChildCount() == 0 || GetChild(0) is not CardVisual visual) return;
        visual.SetVisualState(_visualHovered, _visualSelected, Disabled);
        visual.SetKeyboardFocus(_lastFocus);
    }
    public void RequestDetail() { if (!_faceDown) DetailRequested?.Invoke(Card); }
    // 折扣只影响本次战斗的显示，不改卡牌实例或图鉴的基础费用。
    public void SetBattleCost(int cost)
    {
        if (_faceDown || Card == null) return;
        cost = System.Math.Max(0, cost);
        var text = UsesVariableCost(Card) ? "X" : cost.ToString();
        if (_battleCost == cost && _battleCostText == text) return;
        _battleCost = cost;
        _battleCostText = text;
        if (GetChildCount() > 0 && GetChild(0) is CardVisual face) face.SetBoundCost(text);
        if (_dragVisual is { } drag && GodotObject.IsInstanceValid(drag)) drag.SetBoundCost(text);
        RefreshPreviewTooltip();
    }
    public override Variant _GetDragData(Vector2 atPosition)
    {
        if (_faceDown || Disabled) return default;
        _dragVisual = CreateVisual();
        SetDragPreview(_dragVisual);
        Rotation = 0;
        ZIndex = 60;
        return GetInstanceId();
    }
    public override void _Notification(int what)
    {
        if (what != NotificationDragEnd) return;
        _dragVisual = null;
        if (GetParent() is HandFan fan) fan.ArrangeCards(true);
    }
    public void SetActionPreview(string target, string result)
    {
        if (_faceDown || Card == null) return;
        _previewTarget = target.Trim();
        _previewResult = result.Trim().Replace('；', '\n');
        RefreshPreviewTooltip();
    }
    public void ClearActionPreview()
    {
        _previewTarget = _previewResult = "";
        RefreshPreviewTooltip();
    }
    private void RefreshPreviewTooltip()
    {
        if (_faceDown || Card == null) return;
        if (!Card.CanPlay)
        {
            TooltipText = $"冷却剩余 {Card.CooldownRemaining} 回合，左键查看详情";
            return;
        }
        var cost = _battleCostText ?? CostText(Card);
        if (cost == "X" && _battleCost.HasValue) cost = $"X = {_battleCost.Value}";
        if (_previewTarget.Length == 0 && _previewResult.Length == 0)
        {
            TooltipText = (_battleCost.HasValue ? $"{cost} AP · " : "") + "左键选择并预览卡牌";
            return;
        }
        // 提示跟随当前目标，留出整张插画和战场命中区域。
        TooltipText = $"{cost} AP" + (_previewTarget.Length == 0 ? "" : $" · {_previewTarget}") +
            (_previewResult.Length == 0 ? "" : $"\n{_previewResult}");
    }

    // 复用入场和重排共用的卡面资源，避免释放上一张牌时重新加载同一路径。
    private static readonly System.Collections.Generic.Dictionary<string, PackedScene> TileScenes = new();
    private CardVisual CreateVisual()
    {
        var fileName = CardVisual.ArtKey(Card.Definition);
        var path = $"res://scenes/ui/cards/cards/{fileName}.tscn";
        if (!ResourceLoader.Exists(path, "PackedScene")) path = "res://scenes/components/card_visual.tscn";
        if (!TileScenes.TryGetValue(path, out var scene)) TileScenes[path] = scene = GD.Load<PackedScene>(path);
        var visual = scene.Instantiate<CardVisual>();
        visual.Bind(Card);
        if (_battleCostText != null) visual.SetBoundCost(_battleCostText);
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
