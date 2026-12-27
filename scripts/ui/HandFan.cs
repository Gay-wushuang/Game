using Godot;
using System;

public partial class HandFan : Control
{
    public static readonly Vector2 NormalCardSize = CardVisual.NativeSize;
    public const float HoverScale = 1.05f;
    private const float BattleHoverScale = 1.14f;
    private bool _battleHand, _deploying;
    internal bool BattleHand => _battleHand;
    private float _deployment;
    private Tween? _deploymentTween, _layoutTween;
    private float _dealProgress = 1;
    public float DealProgress
    {
        get => _dealProgress;
        set { _dealProgress = value; ArrangeCards(); }
    }
    private int _selected = -1;
    private int _hovered = -1;

    public override void _Ready()
    {
        Resized += () => ArrangeCards();
        ChildEnteredTree += child => CallDeferred(MethodName.RegisterCard, child);
        ChildExitingTree += child => { if (child.GetIndex() == _hovered) _hovered = -1; };
    }

    public void SetSelected(int index) { _selected = index; ArrangeCards(true); }

    // Only the battle screen calls this. The deck preview and duel use the flat hand.
    public void SetDeploying(bool value)
    {
        var firstLayout = !_battleHand;
        _battleHand = true;
        if (_deploying == value)
        {
            if (firstLayout) ArrangeCards();
            return;
        }

        _deploying = value;
        _hovered = -1;
        // Leave the individual cards' cooldowns and battle input locks untouched.
        MouseBehaviorRecursive = value ? MouseBehaviorRecursiveEnum.Disabled : MouseBehaviorRecursiveEnum.Inherited;
        _deploymentTween?.Kill();
        _deploymentTween = CreateTween().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        _deploymentTween.TweenMethod(Callable.From<float>(SetDeploymentProgress), _deployment, value ? 1f : 0f, .26);
    }

    private void SetDeploymentProgress(float progress)
    {
        // The arena may rebuild all CardTiles when a hero is placed. Animate the
        // hand's offset so replacement cards continue from the current position.
        _deployment = progress;
        Modulate = new Color(Colors.White, Mathf.Lerp(1f, .42f, progress));
        ArrangeCards();
    }

    public void RegisterCard(Node node)
    {
        if (node is not Control card || card.GetParent() != this || card.HasMeta("hand_fan_registered")) return;
        card.SetMeta("hand_fan_registered", true);
        card.MouseEntered += () =>
        {
            if (_deploying) return;
            _hovered = card.GetIndex();
            ArrangeCards(true);
        };
        card.MouseExited += () =>
        {
            if (_hovered != card.GetIndex()) return;
            _hovered = -1;
            ArrangeCards(true);
        };
        ArrangeCards();
    }

    public void ArrangeCards(bool animated = false)
    {
        _layoutTween?.Kill();
        _layoutTween = null;
        var cards = GetChildren();
        var count = cards.Count;
        if (count == 0) { _hovered = -1; return; }
        if (_hovered >= count) _hovered = -1;
        if (animated && IsInsideTree() && _dealProgress >= 1 && !_deploying && _deployment <= 0)
            _layoutTween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);

        var height = _battleHand ? NormalCardSize.Y : Mathf.Min(NormalCardSize.Y, Size.Y);
        var width = height * NormalCardSize.X / NormalCardSize.Y;
        // 给左下角的详情和右下角的回合键各留出一张斜签的空间。
        var margin = _battleHand ? Mathf.Max(26, 380 - GlobalPosition.X) : 12;
        var available = Mathf.Max(0, Size.X - width - margin * 2);
        var spread = count <= 1 ? 0 : Mathf.Min(width + (_battleHand ? -6 : 8), available / (count - 1));
        var totalWidth = width + spread * Math.Max(0, count - 1);
        var start = (Size.X - totalWidth) / 2f;
        var center = (count - 1) / 2f;
        var focused = _deploying ? -1 : _hovered >= 0 ? _hovered : _selected;

        for (var index = 0; index < count; index++)
        {
            if (cards[index] is not Control card) continue;
            var distance = index - center;
            var x = start + spread * index;
            if (focused >= 0 && spread < width)
            {
                var room = _battleHand ? Mathf.Max(0, start - margin + 8) : start;
                x += Math.Sign(index - focused) * Mathf.Min(room, width - spread + (_battleHand ? 20 : 4));
            }
            if (card is CardTile tile) tile.SetSelectedVisual(!_deploying && index == _selected);
            var active = index == focused;
            var formalPixelCard = card is CardTile || HasFormalVisual(card);
            var angle = active || formalPixelCard ? 0f : Mathf.Clamp(distance * 4f, -12f, 12f);
            var scale = index == _hovered && !formalPixelCard ? HoverScale : 1f;
            var y = active ? 8f : 8f + Mathf.Min(20f, distance * distance * 1.6f);
            if (_battleHand)
            {
                // Bound the arc even at eight cards. The bottom margin includes the
                // tilted outer corners, keeping the title strip inside the viewport.
                var arc = distance / Mathf.Max(1.5f, center);
                angle = active ? 0f : arc * 5f;
                scale = active ? BattleHoverScale : 1f;
                y = Size.Y - height - 25f + 14f * arc * arc + height * .65f * _deployment;
                // Keep the bottom hit area under the pointer while the face rises.
                if (active) y -= 12f;
            }
            if (_dealProgress < 1)
            {
                var stagger = index / (float)Math.Max(1, count - 1) * .32f;
                var travel = Mathf.Clamp((_dealProgress - stagger) / .68f, 0, 1);
                y += (Size.Y + 40) * Mathf.Pow(1 - travel, 3);
            }
            if (formalPixelCard) { x = Mathf.Round(x); y = Mathf.Round(y); }
            var position = new Vector2(x, y);
            var size = new Vector2(width, height);
            card.PivotOffset = size / 2f;
            card.ZIndex = active ? 50 : index;
            ApplyLayout(card, position, size, Mathf.DegToRad(angle), Vector2.One * scale, _layoutTween);
        }
    }

    private static void ApplyLayout(Control card, Vector2 position, Vector2 size, float rotation, Vector2 scale, Tween? tween)
    {
        card.Size = size;
        if (tween == null)
        {
            card.Position = position;
            card.Rotation = rotation;
            card.Scale = scale;
            return;
        }

        tween.TweenProperty(card, "position", position, .16);
        tween.TweenProperty(card, "rotation", rotation, .16);
        tween.TweenProperty(card, "scale", scale, .16);
    }

    private static bool HasFormalVisual(Control card)
    {
        foreach (var child in card.GetChildren()) if (child is CardVisual) return true;
        return false;
    }
}
