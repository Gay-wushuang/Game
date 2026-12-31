using Godot;

public partial class ModeSelect : Control
{
    public override void _Ready()
    {
        GetNode<Control>("Bg").Visible = false;
        GetNode<Control>("PlayerBar").Visible = false;
        var unlocked = ReliefProgress.Unlocked;
        var column = PeripheralLayout.Build(this, "选择模式", unlocked
            ? "回到北门探索另一条路线，或带上自己的卡组前往学院。"
            : "从北门开始。达成任一结局后，其他模式开放。", "star");
        var featured = Row(column, 1.35f);
        var chapter = new Button { Name = "ReliefChapterButton" };
        var endings = ReliefProgress.Endings;
        Mode(featured, chapter, "剧情模式",
            endings.Count > 0 ? $"第一章 · 换防　已见 {endings.Count} 个结局" : "第一章 · 换防",
            "archive", "story", SceneRouter.Scenes.Battle);
        chapter.Owner = this;
        chapter.UniqueNameInOwner = true;
        if (endings.Count > 0) chapter.TooltipText = "第一章 · 换防\n已达成的结局\n" + string.Join("\n", endings);
        if (!unlocked)
        {
            foreach (var name in new[] { "%ChallengeButton", "%ArenaButton", "%PvpButton" })
                GetNode<Button>(name).Hide();
            return;
        }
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
        var saves = PeripheralLayout.Button("BattleSavesButton", "对局存档",
            () => SceneRouter.Instance.GoTo(SceneRouter.Scenes.BattleSaves));
        saves.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        column.AddChild(saves);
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
        if (destination == SceneRouter.Scenes.Battle) button.Pressed += EnterRelief;
        else button.Pressed += () => OpenMode(destination);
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

    internal static void EnterRelief()
    {
        BattleScenarioSession.Clear();
        ReliefSession.Start();
        SceneRouter.Instance.LoadAndEnter(SceneRouter.Scenes.Battle);
    }

    private static void OpenMode(string destination)
    {
        BattleScenarioSession.Clear();
        ReliefSession.Clear();
        SceneRouter.Instance.GoTo(destination);
    }
}
