public partial class DeckEdit : PrepareUi
{
    public override void _Ready()
    {
        DeckPresetStore.EditingPreset ??= new DeckPreset { Name = "新卡组" };
        base._Ready();
    }
}
