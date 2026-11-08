using Godot;
public partial class LabUi : Control
{
    public override void _Ready() => PeripheralLayout.Empty(this, "研发基地", "研发", "当前没有可用的研发项目。");
}
