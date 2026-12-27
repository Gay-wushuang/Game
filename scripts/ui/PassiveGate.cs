using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class PassiveGate : PanelContainer
{
    public event System.Action<CardInstance>? DetailRequested;
    private static readonly Color Enemy = BattleDecoration.Foe, Ally = BattleDecoration.Ally,
        Ink = BattleDecoration.Ink, Paper = BattleDecoration.Paper, Gold = new("ffd17c"),
        Leather = new("383057"), Gilt = new("ae6646");
    private static readonly Vector2 CoverSize = new(200, 112);
    private const int Gap = 12;

    public bool Expanded { get; private set; }
    public int CardCount => PlayerCardCount + EnemyCardCount;
    public int PlayerCardCount => _playerCards.Count;
    public int EnemyCardCount { get; private set; }
    public CardTile? ExpandedPlayerCard { get; private set; }

    private readonly List<CardInstance> _playerCards = [];
    private bool _hovered;
    private PopupPanel _expandedPanel = null!;
    private Control _spread = null!, _leaf = null!;
    private HBoxContainer _rows = null!;
    private Tween? _turn;
    private float _progress;
    private Font _display = null!;

    public override void _Ready()
    {
        MouseDefaultCursorShape = CursorShape.PointingHand;
        TextureFilter = TextureFilterEnum.Nearest;
        FocusMode = FocusModeEnum.All;
        TooltipText = "打开伏牌书，查看双方伏牌";
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _display = new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = .65f };
        MouseEntered += () => { _hovered = true; QueueRedraw(); };
        MouseExited += () => { _hovered = false; QueueRedraw(); };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += QueueRedraw;

        _expandedPanel = new PopupPanel { Unresizable = true, TransparentBg = true, Transparent = true };
        _expandedPanel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _expandedPanel.PopupHide += OnPopupHidden;
        AddChild(_expandedPanel);
        _spread = new Control { TextureFilter = TextureFilterEnum.Nearest };
        _expandedPanel.AddChild(_spread);
        _spread.Draw += DrawSpread;
        _spread.Resized += _spread.QueueRedraw;
        _rows = new HBoxContainer();
        _spread.AddChild(_rows);
        _rows.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _rows.OffsetTop = 96;
        _rows.OffsetBottom = -76;
        _rows.OffsetLeft = 42;
        _rows.OffsetRight = -42;
        _rows.AddThemeConstantOverride("separation", 84);

        _leaf = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _spread.AddChild(_leaf);
        _leaf.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _leaf.Draw += DrawTurningLeaf;
        var close = new Button
        {
            Text = "×", TooltipText = "合上伏牌书", MouseDefaultCursorShape = CursorShape.PointingHand,
            Shortcut = new Shortcut { Events = [new InputEventKey { Keycode = Key.Escape }] },
            CustomMinimumSize = new Vector2(44, 44)
        };
        _spread.AddChild(close);
        close.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 13);
        close.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = Ink });
        close.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color("a62648") });
        close.AddThemeColorOverride("font_color", Paper);
        close.AddThemeFontSizeOverride("font_size", 28);
        close.Pressed += _expandedPanel.Hide;
        GuiInput += OnGuiInput;
    }

    public void SetCards(IEnumerable<BattleState.PlacedPassive> cards)
    {
        // The opponent's face, order and slot are never retained by this view.
        _playerCards.Clear();
        EnemyCardCount = 0;
        foreach (var card in cards.OrderBy(card => card.SlotIndex))
        {
            if (card.OwnerId == "player") _playerCards.Add(card.Card);
            else EnemyCardCount++;
        }
        QueueRedraw();
        if (Expanded) RefreshExpandedPanel();
    }

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var hot = _hovered || HasFocus() || Expanded;
        var scale = Size / CoverSize;
        DrawSetTransform(Vector2.Zero, 0, scale);
        DrawColoredPolygon([new(38,16), new(200,7), new(188,105), new(41,111)], new Color(Ink, .6f));
        DrawColoredPolygon([new(36,11), new(197,4), new(188,97), new(37,104)], Ink);
        DrawColoredPolygon([new(66,11), new(201,5), new(189,19), new(192,10)], hot ? Ally : Gold);
        DrawString(_display, new(91,36), "伏牌", HorizontalAlignment.Left, -1, 23, Paper);
        DrawColoredPolygon([new(169,16), new(180,25), new(167,34), new(172,25)], hot ? Ally : Gold);
        DrawLine(new(82,44), new(181,40), new Color(Paper,.28f), 1);
        DrawCount(66, "敌方", EnemyCardCount, Enemy);
        DrawCount(91, "我方", PlayerCardCount, Ally);
        DrawSetTransformMatrix(new Transform2D(-.105f, new Vector2(0, hot ? 8 : 12)).Scaled(scale));
        DrawCover(hot);
    }

    private void DrawCount(float y, string side, int count, Color accent)
    {
        DrawString(_display, new(91,y), side, HorizontalAlignment.Left, -1, 18, accent);
        DrawString(_display, new(143,y), count.ToString(), HorizontalAlignment.Left, -1, 21, Paper);
        DrawString(GetThemeDefaultFont(), new(158,y), $"/{BattleState.PassiveGateCapacity}",
            HorizontalAlignment.Left, -1, 16, new Color("c2c3d2"));
    }

    private void DrawCover(bool hot)
    {
        // Bound spine, two separate covers, page edges and a silk bookmark.
        DrawColoredPolygon([new(2,5), new(9,1), new(75,1), new(80,8), new(80,94),
            new(73,99), new(6,99), new(2,94)], Ink);
        DrawRect(new(7,85,68,10), Gilt);
        DrawRect(new(12,83,62,9), Paper);
        DrawLine(new(18,89), new(68,89), new Color("c89868"), 1);
        DrawColoredPolygon([new(23,86), new(36,86), new(34,103), new(28,98), new(21,103)], Enemy);
        DrawRect(new(5,3,73,84), Ink);
        DrawRect(new(6,4,69,79), Gold);
        DrawRect(new(8,6,65,75), Leather);
        DrawColoredPolygon([new(18,6), new(73,6), new(73,24), new(18,64)], new Color("544475"));
        DrawRect(new(6,5,11,78), new Color("241d39"));
        DrawRect(new(7,6,3,75), new Color("806a9b"));
        DrawRect(new(16,5,2,78), Gilt);
        foreach (var y in new[] { 12, 70 })
        {
            DrawRect(new(4,y,14,6), Gilt);
            DrawRect(new(4,y,14,3), Gold);
        }
        var trim = hot ? Paper : Gold;
        DrawPolyline([new(22,18), new(29,11), new(62,11), new(69,18), new(69,69),
            new(62,76), new(29,76), new(22,69), new(22,18)], trim, 1);
        DrawColoredPolygon([new(57,5), new(74,5), new(74,22)], Gold);
        DrawColoredPolygon([new(57,82), new(74,65), new(74,82)], Gold);
        DrawPolyline([new(46,15), new(67,44), new(46,72), new(25,44), new(46,15)], trim, 2);
        DrawRect(new(13,37,68,14), Ink);
        DrawRect(new(15,40,64,8), Gilt);
        DrawRect(new(15,40,64,2), trim);

        // A stamped wax seal. The slit and facets stay distinct at HUD size.
        var center = new Vector2(46,44);
        DrawCircle(center, 20, Ink);
        DrawCircle(center, 17, trim);
        DrawCircle(center, 15, new Color("811c43"));
        DrawCircle(center + Vector2.Up, 13, new Color("dc3649"));
        DrawArc(center, 12, -2.9f, -1.2f, 8, new Color("ff9176"), 2);
        DrawColoredPolygon([new(46,32), new(49,41), new(56,44), new(49,47),
            new(46,56), new(43,47), new(36,44), new(43,41)], trim);
        DrawColoredPolygon([new(46,39), new(49,44), new(46,49), new(43,44)], Ink);
        if (hot || CardCount > 0)
            DrawColoredPolygon([new(71,-3), new(73,5), new(81,7), new(73,9),
                new(71,17), new(69,9), new(61,7), new(69,5)], Paper);
    }

    private void RefreshExpandedPanel()
    {
        ExpandedPlayerCard = null;
        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        AddPage(EnemyCardCount, true);
        AddPage(PlayerCardCount, false);
        _spread.QueueRedraw();
    }

    private void AddPage(int count, bool faceDown)
    {
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _rows.AddChild(scroll);
        var row = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Pass, Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        row.AddThemeConstantOverride("separation", Gap);
        scroll.AddChild(row);
        for (int i = 0; i < count; i++)
        {
            if (faceDown)
            {
                var back = CardTile.CreateBackTexture();
                back.CustomMinimumSize = CardTile.NativeSize;
                row.AddChild(back);
            }
            else
            {
                var tile = new CardTile();
                row.AddChild(tile);
                tile.Setup(_playerCards[i]);
                // Placed cards can always be inspected, never played a second time by dragging.
                tile.Disabled = false;
                tile.SetDragForwarding(Callable.From<Vector2, Variant>(_ => default), default, default);
                tile.TooltipText = "查看伏牌详情";
                tile.MouseDefaultCursorShape = CursorShape.PointingHand;
                ExpandedPlayerCard ??= tile;
                tile.CardChosen += InspectCard;
                tile.DetailRequested += InspectCard;
            }
        }
    }

    private void DrawSpread()
    {
        var w = _spread.Size.X;
        var h = _spread.Size.Y;
        if (w < 200 || h < 200) return;
        var mid = w / 2;
        _spread.DrawRect(new(1,25,w-2,h-30), Ink);
        _spread.DrawRect(new(6,30,w-12,h-41), Leather);
        _spread.DrawRect(new(12,35,w-24,h-53), Gold, false, 2);
        for (var side = -1; side <= 1; side += 2)
        {
            var edge = side < 0 ? 22 : w - 22;
            var fold = mid + side * 52;
            var lip = edge - side * 26;
            Vector2[] sheet = [new(mid,34), new(fold,15), new(lip,10), new(edge,13),
                new(edge,h-43), new(lip,h-46), new(fold,h-41), new(mid,h-22)];
            _spread.DrawColoredPolygon(sheet.Select(p => p + new Vector2(side*4,12)).ToArray(), Gilt);
            _spread.DrawColoredPolygon(sheet.Select(p => p + new Vector2(side*2,8)).ToArray(), new Color("e2bf8e"));
            _spread.DrawColoredPolygon(sheet, Paper);
            _spread.DrawColoredPolygon([new(mid,34), new(fold,15), new(mid+side*22,39),
                new(mid+side*22,h-37), new(fold,h-41), new(mid,h-22)], new Color("e9d3ad"));
            _spread.DrawLine(new(mid+side*4,35), new(mid+side*4,h-28), new Color("b48863"), 2);
            _spread.DrawLine(new(edge-side*9,33), new(edge-side*9,h-54), new Color("d9b27b"), 1);
            var x = mid + side * mid / 2;
            var enemy = side < 0;
            var count = enemy ? EnemyCardCount : PlayerCardCount;
            var color = enemy ? Enemy : Ally;
            var title = enemy ? "敌方伏牌" : "我方伏牌";
            _spread.DrawColoredPolygon([new(x-99,38), new(x+113,32), new(x+98,78), new(x-113,84)], Ink);
            _spread.DrawColoredPolygon([new(x-99,38), new(x-90,38), new(x-104,84), new(x-113,84)], color);
            _spread.DrawString(_display, new(x-76,68), title, HorizontalAlignment.Left, -1, 24, Paper);
            _spread.DrawString(_display, new(x+40,66), $"{count}/{BattleState.PassiveGateCapacity}",
                HorizontalAlignment.Left, -1, 22, color);
            var footer = count == 0 ? "尚未设置伏牌" : enemy ? "触发前仅显示牌背" : "点击伏牌查看详情";
            _spread.DrawString(_display, new(x-105,h-57), footer, HorizontalAlignment.Center, 210, 17, Leather);
            if (count == 0) DrawEmptyPage(new(x, h/2 + 10));
        }
        _spread.DrawColoredPolygon([new(mid-10,27), new(mid+10,27), new(mid+10,98),
            new(mid,87), new(mid-10,98)], new Color("a62648"));
        _spread.DrawColoredPolygon([new(mid,38), new(mid+6,49), new(mid,60), new(mid-6,49)], Gold);
    }

    private void DrawEmptyPage(Vector2 p)
    {
        var line = new Color("c99f73");
        _spread.DrawRect(new Rect2(p-new Vector2(59,78), new Vector2(118,156)), line, false, 2);
        _spread.DrawArc(p,39,0,Mathf.Tau,48,line,2);
        _spread.DrawPolyline([p+new Vector2(0,-58), p+new Vector2(48,0), p+new Vector2(0,58),
            p+new Vector2(-48,0), p+new Vector2(0,-58)],line,2);
        _spread.DrawColoredPolygon([p+new Vector2(0,-29), p+new Vector2(6,-6), p+new Vector2(23,0),
            p+new Vector2(6,6), p+new Vector2(0,29), p+new Vector2(-6,6),
            p+new Vector2(-23,0), p+new Vector2(-6,-6)],line);
    }

    private void DrawTurningLeaf()
    {
        // Turn a loose page over the spine. Cards underneath keep their final hit boxes.
        var middle = _leaf.Size.X / 2;
        var height = _leaf.Size.Y;
        var reach = (middle - 24) * Mathf.Cos(Mathf.Pi * _progress);
        if (Mathf.Abs(reach) < 2 || _progress >= 1) return;
        var tip = middle + reach;
        var lift = 10 * Mathf.Sin(Mathf.Pi * _progress);
        var face = reach > 0 ? Paper : new Color("f4e0bd");
        _leaf.DrawColoredPolygon([new(middle,34), new(tip,13-lift), new(tip,height-43-lift),
            new(middle,height-22)], new Color(face, 1 - Mathf.SmoothStep(.6f,1,_progress)));
        _leaf.DrawLine(new(tip,13-lift), new(tip,height-43-lift), Gilt, 2);
    }

    private void InspectCard(CardInstance card)
    {
        _expandedPanel.Hide();
        DetailRequested?.Invoke(card);
    }

    private void OnGuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }
            && !input.IsActionPressed("ui_accept")) return;
        if (Expanded) _expandedPanel.Hide();
        else
        {
            Expanded = true;
            RefreshExpandedPanel();
            var count = Mathf.Max(1, Mathf.Max(PlayerCardCount, EnemyCardCount));
            var width = Mathf.Max(760, Mathf.CeilToInt((CardTile.NativeSize.X + Gap) * count * 2) + 168);
            _expandedPanel.PopupCenteredClamped(new Vector2I(width, 448), .94f);
            _progress = 0;
            _leaf.QueueRedraw();
            _turn = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            _turn.TweenMethod(Callable.From<float>(value => { _progress = value; _leaf.QueueRedraw(); }), 0f, 1f, .24);
            QueueRedraw();
        }
        AcceptEvent();
    }

    private void OnPopupHidden()
    {
        Expanded = false;
        _turn?.Kill();
        _turn = null;
        QueueRedraw();
    }
}
