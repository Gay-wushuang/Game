using Godot;

// Rectangular child buttons would steal the triangular corner of the next panel.
public partial class ComicHitArea : Button
{
    public override bool _HasPoint(Vector2 point) => GetParent<UnitSlot>()._HasPoint(point);
}
