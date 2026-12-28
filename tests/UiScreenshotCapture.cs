using Godot;
using System;
using System.IO;
using System.Linq;

public partial class UiScreenshotCapture : Node
{
    public override async void _Ready()
    {
        const string profileVariable = "RULE_EVOLUTION_PROFILE_PATH";
        var originalProfile = System.Environment.GetEnvironmentVariable(profileVariable);
        DirectoryInfo? profile = null;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var scene = args.FirstOrDefault(value => value.StartsWith("--scene=", StringComparison.Ordinal))?[8..];
            var output = args.FirstOrDefault(value => value.StartsWith("--output=", StringComparison.Ordinal))?[9..];
            var requestedSize = args.FirstOrDefault(value => value.StartsWith("--size=", StringComparison.Ordinal))?[7..];
            if (string.IsNullOrWhiteSpace(scene) || string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("需要 --scene= 与 --output= 参数");
            var storyStage = args.FirstOrDefault(value => value.StartsWith("--story-stage=", StringComparison.Ordinal))?[14..];
            if (storyStage != null)
            {
                if (!int.TryParse(storyStage, out var stageId) || StoryRun.FindStage(stageId) == null)
                    throw new InvalidOperationException($"无效的截图关卡：{storyStage}");
                profile = Directory.CreateTempSubdirectory("rule-evolution-story-screenshot-");
                System.Environment.SetEnvironmentVariable(profileVariable, profile.FullName);
                var save = new CampaignSave { LastStage = stageId, ClearedStages = [..Enumerable.Range(1, stageId - 1)] };
                if (!PlayerDataFile.Write(Path.Combine(profile.FullName, "campaign_1.json"), save) ||
                    !StoryRun.OpenSlot(1) || !StoryRun.SelectStage(stageId))
                    throw new InvalidOperationException("未能建立指定关卡的截图用档案");
            }
            else if (args.Contains("--story"))
            {
                if (string.IsNullOrWhiteSpace(originalProfile))
                    throw new InvalidOperationException("--story 截图需要单独的 RULE_EVOLUTION_PROFILE_PATH");
                if (!StoryRun.OpenSlot(1) || !StoryRun.SelectStage(1)) throw new InvalidOperationException("未能建立截图用故事档案");
            }
            var viewportSize = ParseSize(requestedSize);
            var viewport = new SubViewport
            {
                Size = viewportSize,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always
            };
            AddChild(viewport);
            var page = GD.Load<PackedScene>(scene).Instantiate<Control>();
            viewport.AddChild(page);
            if (args.Contains("--heroes"))
            {
                page.GetNode<Button>("%PrevButton").EmitSignal(Button.SignalName.Pressed);
                var hero = page.GetNode<GridContainer>("%CardGrid").GetChild<Button>(1);
                hero.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
            }
            for (var frame = 0; frame < 8; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            using var image = viewport.GetTexture().GetImage();
            var error = image.SavePng(output);
            if (error != Error.Ok) throw new InvalidOperationException($"截图保存失败：{error}");
            viewport.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GD.Print($"UI_SCREENSHOT_OK {output}");
            GetTree().Quit(0);
        }
        catch (Exception exception)
        {
            GD.PushError("UI_SCREENSHOT_FAILED: " + exception);
            GetTree().Quit(1);
        }
        finally
        {
            if (profile != null)
            {
                System.Environment.SetEnvironmentVariable(profileVariable, originalProfile);
                profile.Delete(recursive: true);
            }
        }
    }

    private static Vector2I ParseSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return new Vector2I(1920, 1080);
        var parts = value.Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height) || width <= 0 || height <= 0)
        {
            throw new InvalidOperationException($"无效的 --size={value}，格式应为宽x高");
        }

        return new Vector2I(width, height);
    }
}
