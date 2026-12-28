using Godot;

public partial class MainMenu : Control
{
    public override void _Ready()
    {
        DisplaySettings.Load();
        AudioManager.Instance?.PlayMainMenuMusic();
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(AcademyArt.Background("academy"));
        AddChild(new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/art/ui/s2_main_menu/shade.svg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            AnchorRight = 1, AnchorBottom = 1,
        });
        var logo = new HBoxContainer { Name = "GameLogo", Alignment = BoxContainer.AlignmentMode.Center };
        logo.AddThemeConstantOverride("separation", 16);
        var crest = AcademyArt.Emblem("heroes", 108);
        crest.Texture = GD.Load<Texture2D>("res://assets/art/ui/academy/crest.png");
        logo.AddChild(crest);
        var title = Caption("法则演进", 72, new Color("ffedbb"));
        title.AddThemeColorOverride("font_outline_color", new Color("101b37"));
        title.AddThemeConstantOverride("outline_size", 10);
        logo.AddChild(title);
        Place(logo, .025f, .055f, .27f, .18f);

        Menu("StartButton", "开始游戏", "story", .285f, SceneRouter.Scenes.ModeSelect);
        Menu("RecruitButton", "招募大厅", "recruit", .38f, SceneRouter.Scenes.Shop);
        Menu("LabButton", "研发基地", "lab", .475f, SceneRouter.Scenes.Lab);
        Menu("PrepareButton", "备战中心", "deck", .57f, SceneRouter.Scenes.DeckSelect);
        var exit = PeripheralLayout.Button("ExitButton", "退出游戏", () => GetTree().Quit());
        Place(exit, .042f, .705f, .157f, .765f);

        var campaign = StoryRun.Latest();
        bool unlocked = ReliefProgress.Unlocked;
        if (!unlocked)
        {
            foreach (var name in new[] { "RecruitButton", "LabButton", "PrepareButton" })
            {
                var button = GetNode<Button>(name);
                button.Disabled = true;
                button.TooltipText = "达成《换防》的任一结局后开放";
            }
            GetNode<Button>("StartButton").TooltipText = "第一章 · 换防";
        }
        ProgressPanel(campaign, unlocked);
        PlayerBar(campaign);
    }

    private void Menu(string name, string title, string icon, float top, string target)
    {
        var button = PeripheralLayout.Button(name, title, () =>
        {
            if (target == SceneRouter.Scenes.ModeSelect && !ReliefProgress.Unlocked) ModeSelect.EnterRelief();
            else SceneRouter.Instance.GoTo(target);
        },
            primary: target == SceneRouter.Scenes.ModeSelect);
        AcademyStyle.Icon(button, icon, AcademyStyle.MenuIcon);
        button.ThemeTypeVariation = "DisplayButton";
        button.AddThemeFontSizeOverride("font_size", 30);
        Place(button, .042f, top, .228f, top + .074f);
    }

    private void ProgressPanel(CampaignSave? campaign, bool unlocked)
    {
        var panel = Frame("ProgressPanel", "panel_outer");
        Place(panel, .745f, .064f, .963f, .32f);
        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        column.AddThemeConstantOverride("separation", 14);
        panel.AddChild(column);
        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 12);
        column.AddChild(heading);
        if (!unlocked)
        {
            heading.AddChild(AcademyArt.Emblem("story", 36));
            heading.AddChild(Caption("第一章 · 换防", 27, AcademyStyle.Gold));
            column.AddChild(Caption("从北门的第三夜开始。", 22));
            column.AddChild(Caption("用战局树回到出牌之前。", 19));
            column.AddChild(Caption("达成任一结局，开放其他模式。", 19, AcademyStyle.Mint));
            return;
        }
        heading.AddChild(AcademyArt.Emblem("star", 36));
        heading.AddChild(Caption("游戏进度", 27, new Color(1, .86f, .57f)));
        var lastStage = StoryRun.FindStage(campaign?.LastStage ?? 0);
        column.AddChild(Caption($"故事通关　{campaign?.ClearedStages.Count ?? 0} / {StoryRun.Stages.Count}", 22));
        column.AddChild(Caption($"最近游玩　{lastStage?.Name ?? "尚无记录"}", 20));
        var deck = Caption($"出战卡组　{DeckPresetStore.Active(CardCatalog.Load()).Name}", 20);
        deck.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        deck.TooltipText = deck.Text;
        deck.MouseFilter = MouseFilterEnum.Pass;
        column.AddChild(deck);
    }

    private void PlayerBar(CampaignSave? campaign)
    {
        var panel = Frame("PlayerBar", "panel_inner");
        Place(panel, .016f, .865f, .984f, .985f);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 24);
        panel.AddChild(row);
        row.AddChild(AcademyArt.Emblem("heroes"));
        row.AddChild(Caption("学院指挥官", 25));
        row.AddChild(AcademyArt.Emblem("merit", 40));
        row.AddChild(Caption($"故事功勋 {campaign?.Merit ?? 0}", 21));
        row.AddChild(new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/art/ui/common/currency_gold_64.png"),
            TextureFilter = TextureFilterEnum.Nearest, CustomMinimumSize = new Vector2(40, 40),
            SizeFlagsVertical = SizeFlags.ShrinkCenter, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore,
        });
        row.AddChild(Caption($"学院补给 {PlayerProgress.Read().Supplies}", 21, new Color(1, .85f, .55f)));

        var settings = PeripheralLayout.Button("SettingsButton", "设置", () => SceneRouter.Instance.GoTo(SceneRouter.Scenes.Settings));
        AcademyStyle.Icon(settings, "settings", 36);
        Place(settings, .865f, .895f, .96f, .955f);
    }

    private static PanelContainer Frame(string name, string texture)
    {
        var frame = new PanelContainer
        {
            Name = name, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore,
        };
        frame.AddThemeStyleboxOverride("panel", AcademyStyle.Panel(texture == "panel_inner"));
        return frame;
    }

    private static Label Caption(string text, int size, Color? color = null)
    {
        var label = PeripheralLayout.Label(text, size, color ?? Colors.White);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        return label;
    }

    private void Place(Control node, float left, float top, float right, float bottom)
    {
        AddChild(node);
        node.AnchorLeft = left;
        node.AnchorTop = top;
        node.AnchorRight = right;
        node.AnchorBottom = bottom;
        node.OffsetLeft = node.OffsetTop = node.OffsetRight = node.OffsetBottom = 0;
    }
}
