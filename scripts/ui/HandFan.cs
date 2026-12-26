using Godot;
using System;

public partial class HandFan : Control
{
    public static readonly Vector2 NormalCardSize = CardVisual.NativeSize;
    public const float HoverScale = 1.05f;
    private int _selected = -1;
    private int _hovered = -1;

    public override void _Ready()
    {
        Resized += () => ArrangeCards();
        ChildEnteredTree += child => CallDeferred(MethodName.RegisterCard, child);
    }

    public void SetSelected(int index) { _selected = index; ArrangeCards(true); }

    public void RegisterCard(Node node)
    {
        if (node is not Control card || card.HasMeta("hand_fan_registered")) return;
        card.SetMeta("hand_fan_registered", true);
        card.MouseEntered += () => { _hovered = card.GetIndex(); ArrangeCards(true); };
        card.MouseExited += () => { if (_hovered == card.GetIndex()) _hovered = -1; ArrangeCards(true); };
        ArrangeCards();
    }

    public void ArrangeCards(bool animated = false)
    {
        var cards = GetChildren();
        var count = cards.Count;
        if (count == 0) { _hovered = -1; return; }
        if (_hovered >= count) _hovered = -1;

        var height = Mathf.Min(NormalCardSize.Y, Size.Y);
        var width = height * NormalCardSize.X / NormalCardSize.Y;
        // Keep both upper corner labels visible whenever the hand fits at native size.
        var available = Mathf.Max(0, Size.X - width - 24);
        var spread = count <= 1 ? 0 : Mathf.Min(width + 8, available / (count - 1));
        var totalWidth = width + spread * Math.Max(0, count - 1);
        var start = (Size.X - totalWidth) / 2f;
        var center = (count - 1) / 2f;

        for (var index = 0; index < count; index++)
        {
            if (cards[index] is not Control card) continue;
            var distance = index - center;
            var x = start + spread * index;
            var focused = _hovered >= 0 ? _hovered : _selected;
            if (focused >= 0 && spread < width)
                x += Math.Sign(index - focused) * Mathf.Min(start, width - spread + 4);
            if (card is CardTile tile) tile.SetSelectedVisual(index == _selected);
            var active = index == _hovered || (_hovered < 0 && index == _selected);
            var formalPixelCard = HasFormalVisual(card);
            var curvedOffset = Mathf.Min(20f, distance * distance * 1.6f);
            var y = active ? 8f : 8f + curvedOffset;
            var rotation = active || formalPixelCard ? 0f : Mathf.DegToRad(Mathf.Clamp(distance * 4f, -12f, 12f));
            var scale = index == _hovered && !formalPixelCard ? new Vector2(HoverScale, HoverScale) : Vector2.One;
            if (formalPixelCard) { x = Mathf.Round(x); y = Mathf.Round(y); }
            var position = new Vector2(x, y);
            var size = new Vector2(width, height);
            card.PivotOffset = size / 2f;
            card.ZIndex = active ? 50 : index;
            ApplyLayout(card, position, size, rotation, scale, animated);
        }
    }

    private static void ApplyLayout(Control card, Vector2 position, Vector2 size, float rotation, Vector2 scale, bool animated)
    {
        if (!animated)
        {
            card.Position = position;
            card.Size = size;
            card.Rotation = rotation;
            card.Scale = scale;
            return;
        }

        var tween = card.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(card, "position", position, .16);
        tween.TweenProperty(card, "size", size, .16);
        tween.TweenProperty(card, "rotation", rotation, .16);
        tween.TweenProperty(card, "scale", scale, .16);
    }

    private static bool HasFormalVisual(Control card)
    {
        foreach (var child in card.GetChildren()) if (child is CardVisual) return true;
        return false;
    }
}
