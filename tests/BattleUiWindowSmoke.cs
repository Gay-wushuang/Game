using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class BattleUiWindowSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            var sizeText = OS.GetCmdlineUserArgs().FirstOrDefault(value => value.StartsWith("--size=", StringComparison.Ordinal))?[7..] ?? "1920x1080";
            var parts = sizeText.Split('x');
            var requested = new Vector2I(int.Parse(parts[0]), int.Parse(parts[1]));
            await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
            GetTree().Root.Mode = Window.ModeEnum.Windowed;
            await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
            GetTree().Root.Size = requested;
            for (var frame = 0; frame < 5; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"WINDOW_DIAGNOSTIC mode={GetTree().Root.Mode} root={GetTree().Root.Size} min={GetTree().Root.MinSize} dsmin={DisplayServer.WindowGetMinSize()} flags={DisplayServer.WindowGetMode()}");
            var actual = DisplayServer.WindowGetSize();
            if (actual != requested) throw new InvalidOperationException($"实际窗口 {actual.X}x{actual.Y}，预期 {requested.X}x{requested.Y}");

            var arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
            AddChild(arena);
            for (var frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var logical = arena.GetViewportRect().Size;
            if (!logical.IsEqualApprox(new Vector2(1920, 1080))) throw new InvalidOperationException($"16:9窗口下逻辑画布异常：{logical}");

            var settings = arena.GetNode<Button>("%SettingsButton");
            var position = settings.GetGlobalRect().GetCenter();
            GetViewport().PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position, ButtonIndex = MouseButton.Left, Pressed = true }, true);
            GetViewport().PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position, ButtonIndex = MouseButton.Left, Pressed = false }, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!arena.GetNode<AcceptDialog>("%SettingsDialog").Visible) throw new InvalidOperationException("Stretch后的GUI点击区域与视觉位置不一致");
            arena.GetNode<AcceptDialog>("%SettingsDialog").Hide();
            foreach (var next in new[] { new Vector2I(1600, 900), new Vector2I(1280, 720), new Vector2I(1920, 1080), requested })
            {
                GetTree().Root.Size = next;
                for (var frame = 0; frame < 5; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (DisplayServer.WindowGetSize() != next) throw new InvalidOperationException($"运行中缩放失败：请求 {next}，实际 {DisplayServer.WindowGetSize()}");
                if (!arena.GetViewportRect().Size.IsEqualApprox(new Vector2(1920, 1080))) throw new InvalidOperationException("运行中缩放后逻辑画布异常");
            }
            // 窗口测试会触发真实音效。先释放战场和播放器，再等待音频线程清理。
            arena.QueueFree();
            AudioManager.Instance.QueueFree();
            await ToSignal(GetTree().CreateTimer(0.1, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"BATTLE_UI_WINDOW_SMOKE_OK {requested.X}x{requested.Y}");
            GetTree().Quit(0);
        }
        catch (Exception exception)
        {
            GD.PushError("BATTLE_UI_WINDOW_SMOKE_FAILED: " + exception);
            GetTree().Quit(1);
        }
    }
}
