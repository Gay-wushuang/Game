using Godot;
public partial class DeckSelect : Control
{
    public override void _Ready() => PeripheralLayout.Empty(this, "备战中心", "卡组", "当前没有可管理的卡组。");
}
