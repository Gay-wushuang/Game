using Godot;

public partial class ModeSelect : Control
{
    public override void _Ready()
    {
        GetNode<Control>("Bg").Visible = false;
        GetNode<Control>("PlayerBar").Visible = false;
        var background = new ColorRect { Color = new Color(.035f, .04f, .055f), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(background); MoveChild(background, 0); background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(margin); margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 60);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 48);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 20); margin.AddChild(column);

        var back = GetNode<Button>("%BackButton");
        back.Reparent(column, false);
        back.Text = "‹  返回";
        back.CustomMinimumSize = new Vector2(150, 55);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        back.FocusMode = FocusModeEnum.All;
        Style(back, false);
        back.Pressed += () => SceneRouter.Instance.Back();
        column.AddChild(Label("选择模式", 38, new Color(.94f, .93f, .95f)));
        column.AddChild(Label("推进故事、完成挑战、参加学院积分赛，或邀请朋友进行双人切磋。", 19, new Color(.62f, .65f, .7f)));
        var cards = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        cards.AddThemeConstantOverride("separation", 18); column.AddChild(cards);
        Mode(cards, GetNode<Button>("%StoryButton"), "故事模式", "学院冒险 · 三章九关",
            "res://assets/art/ui/s2_main_menu/background.png",
            () => OpenMode(SceneRouter.Scenes.LevelSelect), false);
        var training = new Button { Name = "TrainingButton" };
        AddChild(training);
        training.Owner = this;
        training.UniqueNameInOwner = true;
        Mode(cards, training, "训练场", "与 AI 对战或练习出牌",
            "res://assets/art/cards/violent_means/illustration.png", () =>
        {
            OpenMode(SceneRouter.Scenes.Prepare);
        }, true);
        var upcoming = new HBoxContainer();
        upcoming.AddThemeConstantOverride("separation", 18);
        column.AddChild(upcoming);
        ModeEntry(upcoming, GetNode<Button>("%ChallengeButton"), "挑战模式", "特殊规则与奖牌", SceneRouter.Scenes.Challenge);
        ModeEntry(upcoming, GetNode<Button>("%ArenaButton"), "竞技场", "单人积分赛", SceneRouter.Scenes.Arena);
        ModeEntry(upcoming, GetNode<Button>("%PvpButton"), "双人切磋", "同机与局域网", SceneRouter.Scenes.Pvp);
    }

    private static void Mode(Container parent, Button button, string title, string status, string art, System.Action action, bool pixelArt)
    {
        button.Reparent(parent, false);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill; button.SizeFlagsVertical = SizeFlags.ExpandFill;
        button.Text = "";
        button.FocusMode = FocusModeEnum.All;
        Style(button, true);
        button.TooltipText = title + " · " + status;
        button.Pressed += action;
        var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        button.AddChild(inset); inset.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) inset.AddThemeConstantOverride(side, 24);
        var content = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore }; inset.AddChild(content);
        content.AddThemeConstantOverride("separation", 12);
        content.AddChild(new TextureRect
        {
            Texture = GD.Load<Texture2D>(art), SizeFlagsVertical = SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = pixelArt ? TextureRect.StretchModeEnum.KeepAspectCentered : TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = pixelArt ? TextureFilterEnum.Nearest : TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        content.AddChild(Label(title, 30, Colors.White));
        content.AddChild(Label(status, 19, new Color(.85f, .5f, .54f)));
    }

    private static void OpenMode(string destination)
    {
        BattleScenarioSession.Clear();
        StoryRun.StartTraining();
        SceneRouter.Instance.GoTo(destination);
    }

    private static void ModeEntry(Container parent, Button button, string title, string subtitle, string path)
    {
        button.Reparent(parent, false);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.CustomMinimumSize = new Vector2(0, 70);
        button.Text = $"{title} · {subtitle}";
        button.Disabled = false;
        button.FocusMode = FocusModeEnum.All;
        PeripheralLayout.StyleButton(button);
        button.Pressed += () => OpenMode(path);
    }

    private static Label Label(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", size); label.AddThemeColorOverride("font_color", color); return label;
    }
    private static void Style(Button button, bool primary)
    {
        foreach (var state in new[] { "normal", "hover", "pressed" })
        {
            var hover = state != "normal";
            var box = new StyleBoxFlat { BgColor = hover ? new Color(.14f, .13f, .16f) : new Color(.075f, .08f, .10f), BorderColor = primary ? new Color(.7f, .2f, .27f) : new Color(.3f, .31f, .35f), BorderWidthTop = primary ? 4 : 1, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthBottom = 1, ContentMarginLeft = 18, ContentMarginRight = 18 };
            button.AddThemeStyleboxOverride(state, box);
        }
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
    }
}
