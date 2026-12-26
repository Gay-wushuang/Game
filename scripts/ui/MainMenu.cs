using Godot;
using System;
using System.Collections.Generic;

public partial class MainMenu : Control
{
    private const string Art = "res://assets/art/ui/s2_main_menu/";
    private readonly SystemFont _font = new() { FontNames = new[] { "Microsoft YaHei", "Arial" } };
    private readonly SystemFont _bold = new() { FontNames = new[] { "Microsoft YaHei", "Arial" }, FontWeight = 700 };
    private readonly List<(Control Control, int Size)> _fontSizes = new();
    private static readonly Color Text = new(0.91f, 0.90f, 0.91f);
    public override void _Ready()
    {
        GetViewport().SizeChanged += UpdateFontSizes;
        DisplaySettings.Load();
        AudioManager.Instance?.PlayMainMenuMusic();
        MouseFilter = MouseFilterEnum.Ignore;
        var bg = new TextureRect { Texture = GD.Load<Texture2D>(Art + "background.png"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(bg); Rect(bg, 0, 0, 1920, 1080);
        Image("shade.svg", 0, 0, 1920, 958);
        Image("logo.png", 35, 55, 470, 167);
        var line = new ColorRect { Color = new Color(.7f,.6f,.65f,.45f), MouseFilter = MouseFilterEnum.Ignore }; AddChild(line); Rect(line, 76, 321, 78, 824);
        Menu("StartButton", "开始游戏", 315, "primary", SceneRouter.Scenes.ModeSelect);
        Menu("RecruitButton", "招募大厅", 420, "secondary", SceneRouter.Scenes.Shop);
        Menu("LabButton", "研发基地", 525, "secondary", SceneRouter.Scenes.Lab);
        Menu("PrepareButton", "备战中心", 630, "secondary", SceneRouter.Scenes.DeckSelect);
        var exit = new Button { Name = "ExitButton", Text = "◇  退出游戏", Alignment = HorizontalAlignment.Left, MouseDefaultCursorShape = CursorShape.PointingHand }; AddChild(exit); Rect(exit, 78, 750, 245, 804); Font(exit, 23); Empty(exit); exit.Pressed += () => GetTree().Quit();
        var campaign = StoryRun.Latest();
        var lastStage = StoryRun.FindStage(campaign?.LastStage ?? 0);
        var deck = DeckPresetStore.Active(CardCatalog.Load());
        Image("notice.svg", 1470, 73, 1860, 330);
        Label("游戏进度", 1538, 101, 1790, 136, 26, Text);
        Label($"故事通关 {campaign?.ClearedStages.Count ?? 0}/{StoryRun.Stages.Count}", 1506, 195, 1820, 224, 21, Text);
        Label(lastStage == null ? "最近游玩 · 尚无记录" : "最近游玩 · " + lastStage.Name, 1506, 227, 1820, 256, 20, Text);
        Label("出战 · " + deck.Name, 1506, 259, 1820, 288, 19, Text);
        var bar = new ColorRect { Color = new Color(.035f,.04f,.06f,.96f), MouseFilter = MouseFilterEnum.Ignore }; AddChild(bar); Rect(bar, 0, 958, 1920, 1080); Line(0, 958, 1920, 960, new Color(.58f,.50f,.55f)); Line(0, 958, 250, 961, new Color(.75f,.2f,.27f));
        Image("player_badge.svg", 57, 980, 133, 1056);
        Label("学院指挥官", 150, 987, 325, 1020, 23, Text);
        Label($"故事功勋 {campaign?.Merit ?? 0}", 150, 1025, 315, 1050, 17, Text);
        Line(337, 986, 338, 1048, new Color(.6f,.57f,.6f,.45f));
        Label($"学院补给 {PlayerProgress.Read().Supplies}", 365, 1000, 650, 1035, 21, Text);
        var settings = new Button { Name = "SettingsButton", Text = "设置", Alignment = HorizontalAlignment.Left, MouseDefaultCursorShape = CursorShape.PointingHand }; AddChild(settings); Rect(settings, 1747, 990, 1845, 1045); Font(settings, 20); Empty(settings); settings.Pressed += () => SceneRouter.Instance.GoTo(SceneRouter.Scenes.Settings); Image("settings.svg", 1795, 996, 1835, 1038);
    }
    private void Menu(string name, string title, int y, string type, string target)
    {
        var b = new Button { Name = name, Text = "       " + title, Alignment = HorizontalAlignment.Left, MouseDefaultCursorShape = CursorShape.PointingHand }; AddChild(b); Rect(b, 62, y, 406, y+78); Font(b, 30); b.AddThemeFontOverride("font", _bold);
        foreach (var state in new[] { "normal", "hover", "pressed" }) { var style = new StyleBoxTexture { Texture = GD.Load<Texture2D>(Art + type + "_" + state + ".svg"), ContentMarginLeft = 0, ContentMarginRight = 0, ContentMarginTop = 0, ContentMarginBottom = 0 }; b.AddThemeStyleboxOverride(state, style); }
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty()); b.Pressed += () => SceneRouter.Instance.GoTo(target);
    }
    private void Image(string file, int x1, int y1, int x2, int y2) { var image = new TextureRect { Texture = GD.Load<Texture2D>(Art + file), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore }; AddChild(image); Rect(image,x1,y1,x2,y2); }
    private void Label(string text, int x1,int y1,int x2,int y2,int size,Color color) { var label=new Label { Text=text, VerticalAlignment=VerticalAlignment.Center, MouseFilter=MouseFilterEnum.Ignore }; AddChild(label); Rect(label,x1,y1,x2,y2); label.AddThemeFontOverride("font",_font); SetFontSize(label,size); label.AddThemeColorOverride("font_color",color); }
    private void Font(Button b,int size) { b.AddThemeFontOverride("font",_font); SetFontSize(b,size); b.AddThemeColorOverride("font_color",Text); b.AddThemeColorOverride("font_hover_color",Colors.White); b.AddThemeColorOverride("font_pressed_color",Text); }
    private void SetFontSize(Control control, int size) { _fontSizes.Add((control, size)); control.AddThemeFontSizeOverride("font_size", Scaled(size)); }
    private void UpdateFontSizes() { foreach (var (control, size) in _fontSizes) if (IsInstanceValid(control)) control.AddThemeFontSizeOverride("font_size", Scaled(size)); }
    public override void _ExitTree() { GetViewport().SizeChanged -= UpdateFontSizes; }
    private int Scaled(int size) => Math.Max(1, Mathf.RoundToInt(size * GetViewportRect().Size.X / 1920f));
    private static StyleBoxFlat Box(Color bg,Color border,int width) => new() { BgColor=bg, BorderColor=border, BorderWidthLeft=width, BorderWidthRight=width, BorderWidthTop=width, BorderWidthBottom=width };
    private static void Empty(Button b) { b.AddThemeStyleboxOverride("normal",new StyleBoxEmpty()); b.AddThemeStyleboxOverride("hover",Box(new Color(.5f,.5f,.5f,.16f),Colors.Transparent,0)); b.AddThemeStyleboxOverride("pressed",Box(new Color(.5f,.5f,.5f,.28f),Colors.Transparent,0)); b.AddThemeStyleboxOverride("focus",new StyleBoxEmpty()); }
    private void Line(int x1,int y1,int x2,int y2,Color color) { var line=new ColorRect { Color=color, MouseFilter=MouseFilterEnum.Ignore }; AddChild(line); Rect(line,x1,y1,x2,y2); }
    private static void Rect(Control c, int x1,int y1,int x2,int y2) { c.AnchorLeft=x1/1920f; c.AnchorTop=y1/1080f; c.AnchorRight=x2/1920f; c.AnchorBottom=y2/1080f; c.OffsetLeft=0; c.OffsetTop=0; c.OffsetRight=0; c.OffsetBottom=0; }
}
