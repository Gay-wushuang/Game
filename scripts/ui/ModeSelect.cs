using Godot;

public partial class ModeSelect : Control
{
    public override void _Ready()
    {
        GetNode<Control>("Bg").Visible = false;
        GetNode<Control>("PlayerBar").Visible = false;
        var column = PeripheralLayout.Build(this, "选择模式", "推进故事、完成挑战、参加学院积分赛，或邀请朋友进行双人切磋。", "star");
        var featured = Row(column, 1.35f);
        Mode(featured, GetNode<Button>("%StoryButton"), "故事模式", "学院冒险 · 三章九关",
            "forest", "story", SceneRouter.Scenes.LevelSelect);
        var training = new Button { Name = "TrainingButton" };
        Mode(featured, training, "训练场", "与 AI 对战或练习出牌", "training", "heroes", SceneRouter.Scenes.Prepare);
        training.Owner = this;
        training.UniqueNameInOwner = true;
        var competitions = Row(column, 1);
        Mode(competitions, GetNode<Button>("%ChallengeButton"), "挑战模式", "特殊规则与奖牌",
            "archive", "challenge", SceneRouter.Scenes.Challenge);
        Mode(competitions, GetNode<Button>("%ArenaButton"), "竞技场", "单人积分赛",
            "arena", "arena", SceneRouter.Scenes.Arena);
        Mode(competitions, GetNode<Button>("%PvpButton"), "双人切磋", "同机与局域网",
            "orbit", "pvp", SceneRouter.Scenes.Pvp);
    }

    private static HBoxContainer Row(Container parent, float ratio)
    {
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = ratio };
        row.AddThemeConstantOverride("separation", 24);
        parent.AddChild(row);
        return row;
    }

    private static void Mode(Container parent, Button button, string title, string status,
        string landscape, string icon, string destination)
    {
        if (button.GetParent() == null) parent.AddChild(button);
        else button.Reparent(parent, false);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.SizeFlagsVertical = SizeFlags.ExpandFill;
        button.Text = "";
        button.FocusMode = FocusModeEnum.All;
        button.MouseDefaultCursorShape = CursorShape.PointingHand;
        PeripheralLayout.StyleButton(button);
        button.TooltipText = title + " · " + status;
        button.Pressed += () => OpenMode(destination);
        var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        button.AddChild(inset); inset.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) inset.AddThemeConstantOverride(side, 32);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) inset.AddThemeConstantOverride(side, 20);
        var content = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore }; inset.AddChild(content);
        content.AddThemeConstantOverride("separation", 12);
        content.AddChild(new TextureRect
        {
            Texture = AcademyArt.Scenery(landscape), SizeFlagsVertical = SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore,
        });
        var caption = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        caption.AddThemeConstantOverride("separation", 18);
        content.AddChild(caption);
        caption.AddChild(AcademyArt.Emblem(icon, 60));
        var copy = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        caption.AddChild(copy);
        copy.AddChild(PeripheralLayout.Label(title, 29, Colors.White));
        copy.AddChild(PeripheralLayout.Label(status, 19, new Color(.97f, .81f, .56f)));
    }

    private static void OpenMode(string destination)
    {
        BattleScenarioSession.Clear();
        StoryRun.StartTraining();
        SceneRouter.Instance.GoTo(destination);
    }
}
