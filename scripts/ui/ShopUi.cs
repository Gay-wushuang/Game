using Godot;
public partial class ShopUi : Control
{
    public override void _Ready() => PeripheralLayout.Empty(this, "招募大厅", "招募 / 商店", "当前没有可招募角色或可购买商品。");
}
