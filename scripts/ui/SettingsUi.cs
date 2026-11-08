using Godot;
public partial class SettingsUi : Control
{
    public override void _Ready()
    {
        var column = PeripheralLayout.Build(this, "设置", "音频");
        var panel = PeripheralLayout.Panel(column);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; panel.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; content.AddThemeConstantOverride("separation", 24); scroll.AddChild(content);
        content.AddChild(PeripheralLayout.Label("音频设置", 28, new Color(.93f, .91f, .93f)));
        content.AddChild(PeripheralLayout.Label("调整各类声音的音量，修改会自动保存。", 18, new Color(.65f, .65f, .70f)));
        AddVolume(content, "主音量", "MasterVolume", AudioManager.MasterBus);
        AddVolume(content, "音乐音量", "MusicVolume", AudioManager.MusicBus);
        AddVolume(content, "音效音量", "SfxVolume", AudioManager.SfxBus);
        AddVolume(content, "语音音量", "VoiceVolume", AudioManager.VoiceBus);
    }
    private static void AddVolume(VBoxContainer content, string title, string nodeName, string busName)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 64) }; row.AddThemeConstantOverride("separation", 24); content.AddChild(row);
        var label = PeripheralLayout.Label(title, 21, new Color(.9f, .89f, .91f)); label.CustomMinimumSize = new Vector2(150, 0); label.VerticalAlignment = VerticalAlignment.Center; row.AddChild(label);
        var slider = new HSlider { Name = nodeName, MinValue = 0, MaxValue = 100, Step = 1, Value = AudioManager.Instance.GetVolume(busName) * 100, SizeFlagsHorizontal = SizeFlags.ExpandFill }; row.AddChild(slider);
        var value = PeripheralLayout.Label($"{Mathf.RoundToInt((float)slider.Value)}%", 20, new Color(.8f, .78f, .81f)); value.CustomMinimumSize = new Vector2(70, 0); value.HorizontalAlignment = HorizontalAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center; row.AddChild(value);
        slider.ValueChanged += amount => { value.Text = $"{Mathf.RoundToInt((float)amount)}%"; AudioManager.Instance.SetVolume(busName, (float)amount / 100f); };
    }
}
