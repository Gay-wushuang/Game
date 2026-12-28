using Godot;

internal static class AcademyArt
{
    private const string Root = "res://assets/art/ui/academy/";

    // Each control owns its margins and tint. Godot shares the underlying textures.
    internal static StyleBoxTexture Box(string name, int? inset = null)
    {
        var button = name.StartsWith("button_", System.StringComparison.Ordinal);
        var corner = button ? 18 : 20;
        return new StyleBoxTexture
        {
            Texture = GD.Load<Texture2D>($"{Root}{name}.png"),
            TextureMarginLeft = corner, TextureMarginRight = corner,
            TextureMarginTop = corner, TextureMarginBottom = corner,
            ContentMarginLeft = inset ?? (button ? 22 : 28), ContentMarginRight = inset ?? (button ? 22 : 28),
            ContentMarginTop = inset ?? (button ? 10 : 24), ContentMarginBottom = inset ?? (button ? 10 : 24),
        };
    }

    internal static void StyleMeter(ProgressBar meter, string name)
    {
        meter.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        foreach (var layer in new[] { "track", "fill" })
        {
            var style = new StyleBoxTexture
            {
                Texture = GD.Load<Texture2D>($"{Root}{name}_{layer}.png"),
                TextureMarginLeft = 3, TextureMarginRight = 3,
                ContentMarginLeft = 0, ContentMarginRight = 0,
                ContentMarginTop = 0, ContentMarginBottom = 0
            };
            meter.AddThemeStyleboxOverride(layer == "track" ? "background" : "fill", style);
        }
    }

    internal static void BattleButton(Button button, string? icon = null, int width = AcademyStyle.DialogIcon)
    {
        AcademyStyle.Button(button, compact: true, primary: true);
        if (icon != null) AcademyStyle.Icon(button, icon, width);
    }

    internal static Texture2D Icon(string name) => GD.Load<Texture2D>($"{Root}icons/{name}.png");

    internal static TextureRect Emblem(string name, int size = 64) => new()
    {
        Texture = Icon(name), CustomMinimumSize = new Vector2(size, size),
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
    };

    // 主菜单、备战与加载页反复交接同一批背景。保持托管引用，避免换场时纹理句柄同时被回收和重新绑定。
    private static readonly System.Collections.Generic.Dictionary<string, Texture2D> Backgrounds = new();
    internal static Texture2D Scenery(string name)
    {
        if (Backgrounds.TryGetValue(name, out var image) && GodotObject.IsInstanceValid(image)) return image;
        return Backgrounds[name] = GD.Load<Texture2D>($"{Root}backgrounds/{name}.png");
    }

    internal static TextureRect Background(string name)
    {
        var image = new TextureRect
        {
            Name = "AcademyBackground", Texture = Scenery(name),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        image.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return image;
    }

    internal static string Chapter(int chapter) => chapter switch
    {
        1 => "forest", 2 => "archive", 3 => "orbit", _ => "academy",
    };

    internal static string Encounter()
    {
        if (ReliefSession.Active) return ReliefArt.Landscape(1);
        if (StoryRun.CurrentStage is { } stage) return Chapter(stage.ChapterId);
        if (BattleScenarioSession.Current is { } scenario)
            return scenario.ReturnScene == SceneRouter.Scenes.Arena ? "arena" : "archive";
        return "training";
    }
}
