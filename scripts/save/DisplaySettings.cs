using System;
using Godot;

internal static class DisplaySettings
{
    private const string FilePath = "user://display.cfg";
    public static readonly Vector2I[] Resolutions = [new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080)];
    public static bool Fullscreen { get; private set; }
    public static Vector2I Resolution { get; private set; } = Resolutions[2];
    private static bool _loaded;

    public static void Load()
    {
        if (_loaded || DisplayServer.GetName() == "headless") return;
        _loaded = true;
        var config = new ConfigFile();
        if (config.Load(FilePath) != Error.Ok)
        {
            Fullscreen = DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Fullscreen;
            var current = DisplayServer.WindowGetSize();
            if (Array.Exists(Resolutions, size => size == current)) Resolution = current;
            return;
        }
        Fullscreen = config.GetValue("display", "fullscreen", false).AsBool();
        var size = config.GetValue("display", "resolution", Resolution).AsVector2I();
        if (Array.Exists(Resolutions, candidate => candidate == size)) Resolution = size;
        Apply();
    }

    public static bool Set(bool fullscreen, Vector2I size)
    {
        Fullscreen = fullscreen;
        Resolution = size;
        Apply();
        var config = new ConfigFile();
        config.SetValue("display", "fullscreen", Fullscreen);
        config.SetValue("display", "resolution", Resolution);
        return config.Save(FilePath) == Error.Ok;
    }

    private static void Apply()
    {
        if (DisplayServer.GetName() == "headless") return;
        DisplayServer.WindowSetMode(Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
        if (Fullscreen) return;
        var area = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen());
        var available = area.Size - new Vector2I(16, 48);
        var scale = Mathf.Min(1f, Mathf.Min((float)available.X / Resolution.X, (float)available.Y / Resolution.Y));
        var size = new Vector2I(Mathf.Max(640, (int)(Resolution.X * scale)), Mathf.Max(360, (int)(Resolution.Y * scale)));
        DisplayServer.WindowSetSize(size);
        DisplayServer.WindowSetPosition(area.Position + (area.Size - size) / 2);
    }
}
