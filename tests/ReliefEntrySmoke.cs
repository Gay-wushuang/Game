using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReliefEntrySmoke : Node
{
    private const string ProfileKey = "RULE_EVOLUTION_PROFILE_PATH";
    private const string ShotsArg = "--relief-shots=";
    private string? _shots;

    public override void _Ready() => CallDeferred(nameof(Run));

    private async void Run()
    {
        var tree = GetTree();
        Reparent(tree.Root);
        var profile = Directory.CreateTempSubdirectory("rule-evolution-relief-");
        var previous = System.Environment.GetEnvironmentVariable(ProfileKey);
        var code = 0;
        try
        {
            System.Environment.SetEnvironmentVariable(ProfileKey, profile.FullName);
            var option = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith(ShotsArg, StringComparison.Ordinal));
            if (option != null)
            {
                Check(DisplayServer.GetName() != "headless", "截图需要使用窗口渲染");
                _shots = Directory.CreateDirectory(option[ShotsArg.Length..]).FullName;
                tree.Root.GuiEmbedSubwindows = true;
            }
            VerifyLegacyAccess(profile.FullName);
            await VerifyFirstChapter();
            await VerifyEntry();
        }
        catch (Exception error)
        {
            GD.PushError($"RELIEF_ENTRY_SMOKE_FAILED: {error}");
            code = 1;
        }
        finally
        {
            tree.CurrentScene?.QueueFree();
            AudioManager.Instance?.QueueFree();
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            OS.DelayMsec(100); // 等待音频线程处理停播，固定帧率计时器只推进游戏时间。
            await ToSignal(tree.CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
            System.Environment.SetEnvironmentVariable(ProfileKey, previous);
            profile.Delete(recursive: true);
            if (code == 0) GD.Print("RELIEF_ENTRY_SMOKE_OK");
            tree.Quit(code);
        }
    }

    private static void VerifyLegacyAccess(string profile)
    {
        try
        {
            System.Environment.SetEnvironmentVariable(ProfileKey, Path.Combine(profile, "earlier-campaign"));
            Check(PlayerDataFile.Write(Path.Combine(PlayerDataFile.Folder, "campaign_1.json"), new CampaignSave()) &&
                ReliefProgress.Unlocked && ReliefProgress.Endings.Count == 0,
                "旧战役档案不应被新手流程锁住或获得虚构的结局");
            System.Environment.SetEnvironmentVariable(ProfileKey, Path.Combine(profile, "earlier-deck"));
            var cards = CardCatalog.Load();
            var deck = DeckPresetStore.Starter(cards);
            deck.Id = "";
            deck.Name = "旧版构筑";
            Check(DeckPresetStore.Save(deck, cards) && ReliefProgress.Unlocked, "旧版自组卡组未保留访问权");
            Check(ReliefProgress.Complete("初次") && ReliefProgress.Complete("另一路线") && ReliefProgress.Complete("初次")
                && ReliefProgress.FirstEnding == "初次" && ReliefProgress.Endings.SequenceEqual(["初次", "另一路线"]),
                "重复抵达旧结局不能重排或重复收录");
        }
        finally { System.Environment.SetEnvironmentVariable(ProfileKey, profile); }
    }

    private async Task VerifyFirstChapter()
    {
        var router = SceneRouter.Instance;
        Check(PlayerProgress.EnsureProfile() && !ReliefProgress.Unlocked && ReliefProgress.Endings.Count == 0,
            "隔离新档不能继承旧结局，空学院档案不算已完成教学");
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        var menu = await Scene<MainMenu>();
        foreach (var name in new[] { "RecruitButton", "LabButton", "PrepareButton" })
            Check(menu.GetNode<Button>(name).Disabled, $"未走完第一章时 {name} 不应开放");
        Check(!menu.GetNode<Button>("SettingsButton").Disabled && !menu.GetNode<Button>("ExitButton").Disabled,
            "设置和退出必须始终可用");
        await Shot("chapter-first");
        Press(menu.GetNode<Button>("StartButton"));
        await Scene<LoadingUi>();
        var arena = await Scene<TrainingArena>();
        await Until(() => !router.IsTransitioning, "第一章转场结束");
        await FinishArrival(arena);
        Check(ReliefSession.Active && !ReliefProgress.Unlocked,
            "新玩家应直接进入第一章，抵达结局前仍未解锁");
        // 将队伍置于濒死状态后放弃干预，等待真实 AI 攻击与死亡结算。
        var allies = arena.GetNode<Container>("%AllyRow").GetChildren().OfType<UnitSlot>()
            .Where(s => s.Unit != null).ToArray();
        foreach (var slot in allies) slot.Unit!.Hp = 1;
        var end = arena.GetNode<Button>("%EndTurnButton");
        var tree = (Button)arena.FindChild("ReliefTreeButton", true, false);
        for (int i=0; i<5 && !ReliefProgress.Unlocked; i++)
        {
            Press(end);
            await Frame();
            await Until(() => !tree.Disabled, "敌方行动结算");
        }
        Check(allies.Length == 3 && allies.All(s => s.Unit?.Alive != true) &&
            ReliefProgress.Unlocked && ReliefProgress.Endings.Count == 1 && ReliefProgress.FirstEnding.Length > 0,
            "全军阵亡必须形成独立结局并开放后续玩法");
        await Shot("chapter-loss");
        Check(!LegacyCampaign.HasProgress() && PlayerProgress.Read().Supplies == PlayerProgress.StartingSupplies,
            "第一章不应覆盖学院战役进度或发放战役补给");
    }

    private async Task VerifyEntry()
    {
        var router = SceneRouter.Instance;
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        var menu = await Scene<MainMenu>();
        Check(!ReliefSession.Active && !menu.GetNode<Button>("RecruitButton").Disabled &&
            !menu.GetNode<Button>("LabButton").Disabled && !menu.GetNode<Button>("PrepareButton").Disabled,
            "返回主菜单时其他玩法应已开放");
        Press(menu.GetNode<Button>("StartButton"));
        var modes = await Scene<ModeSelect>();
        Check(modes.GetNode<Button>("%ReliefChapterButton").TooltipText.Contains(ReliefProgress.FirstEnding),
            "第一章入口应展示已达成的结局");
        foreach (var name in new[] { "%ReliefChapterButton", "%TrainingButton", "%ChallengeButton", "%ArenaButton", "%PvpButton" })
            Check(modes.GetNodeOrNull<Button>(name) is { Disabled: false } mode && mode.IsVisibleInTree(),
                $"达成换防结局后，模式入口 {name} 应可见且可操作");
        Check(modes.FindChild("StoryButton", true, false) == null, "模式选择不能保留旧九关入口");
        await Shot("chapter-modes");
        Press((Button)modes.FindChild("BattleSavesButton", true, false));
        var saves = await Scene<LevelSelect>();
        Check(saves.FindChild("Campaign1", true, false) == null && saves.GetNode<Button>("%Save1Save").Visible,
            "独立存档页应保留训练对局读取入口");
        router.Back();
        modes = await Scene<ModeSelect>();
        Press(modes.GetNode<Button>("%TrainingButton"));
        var prepare = await Scene<PrepareUi>();
        Check(prepare.FindChild("ReliefButton", true, false) == null &&
            prepare.GetNode<Button>("%StartButton").IsVisibleInTree() && !ReliefSession.Active,
            "AI 训练的战前准备只能从原入口开始训练");
        await Shot("entry");
        router.Back();
        modes = await Scene<ModeSelect>();
        // 用非空且逆序的普通卡组，确保启动试战没有清空或覆盖选择。
        var selected = DeckPresetStore.Active(CardCatalog.Load()).CardIds.AsEnumerable().Reverse().ToArray();
        GameSaveManager.SelectedDeckIds.Clear();
        GameSaveManager.SelectedDeckIds.AddRange(selected);
        string[] team = ["hero_role_8", "hero_role_7", "hero_role_6", "hero_role_5"];
        GameSaveManager.SelectedHeroIds.Clear();
        GameSaveManager.SelectedHeroIds.AddRange(team);
        Press(modes.GetNode<Button>("%ReliefChapterButton"));
        await Scene<LoadingUi>();
        var arena = await Scene<TrainingArena>();
        await Until(() => !router.IsTransitioning, "战斗转场结束");
        await FinishArrival(arena);
        await ToSignal(GetTree().CreateTimer(_shots == null ? .6 : 1.84, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        Check(ReliefSession.Active, "剧情模式应进入换防");
        var state = arena.CaptureSave();
        Check(state.PlayerSlots.Any(u => u is { DefinitionId: "hero_role_1", Hp: 60, MaxHp: 150 }),
            "荆铁应以 60 / 150 生命登场");
        Check(state.PlayerSlots.Any(u => u is { DefinitionId: "hero_role_4", Hp: 16, MaxHp: 80 }),
            "神无月应以 16 / 80 生命登场");
        var courierSlot = arena.GetNode<Container>("%AllyRow").GetChildren().OfType<UnitSlot>().ElementAt(2);
        Check(state.PlayerSlots[2] is { DefinitionId: "relief_courier", Hp: 12, MaxHp: 20, Attack: 6 } &&
            courierSlot.Unit?.Definition is HeroDefinition { battle_portrait: { } portrait } &&
            courierSlot.GetNode<TextureRect>("%CharacterSprite").Texture == portrait,
            "传令兵缺少真实战位或没有显示自己的专用立绘");
        Check(arena.FindChild("ReliefCourier", true, false) == null, "试战仍有旁路传令兵按钮");
        Check(state.PlayerHeroBagIds.Count == 0 && !arena.RequiresHeroDeployment(), "试战开局仍有待命英雄");
        var hand = state.PlayerDeck.Hand.Select(c => c.Id).ToArray();
        var sharedHeroes = TrainingContent.Catalog().heroes;
        var actualIron = arena.GetNode<Container>("%AllyRow").GetChild<UnitSlot>(0).Unit!;
        Check(actualIron.Definition == sharedHeroes.Single(h=>h.id.ToString() == actualIron.Id),
            "章节英雄应来自训练场的正式资源");
        Check(hand.Length == 4 && hand.Contains("card_heavy_armor") && hand.Contains("card_backstab"),
            $"起手应有四张锦囊并包含重甲和背刺，实际为 {string.Join("、", hand)}");
        Check(GameSaveManager.SelectedDeckIds.SequenceEqual(selected), "换防开局改动了普通出战卡组");
        await Shot("arena");
        await Inspect(arena, "ReliefGuideButton", "ReliefGuide", "guide");
        await Inspect(arena, "ReliefTreeButton", "ReliefTreeDialog", "tree");
        Check(GameSaveManager.SelectedDeckIds.SequenceEqual(selected), "查看手册或战局树改动了普通出战卡组");
        Check(GameSaveManager.SelectedHeroIds.SequenceEqual(team), "换防覆盖了普通模式下的英雄阵容");
        Press(arena.GetNode<Button>("%SettingsButton"));
        await Until(() => arena.GetNode<AcceptDialog>("%SettingsDialog").Visible, "剧情设置");
        Press(arena.GetNode<Button>("%SaveExitButton"));
        var leave = (ConfirmationDialog)arena.FindChild("ReliefConfirmExit", true, false);
        Check(leave.Visible, "离开剧情应请求确认");
        leave.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        await Scene<MainMenu>();
        Check(!ReliefSession.Active, "退出剧情后没有清理剧情状态");
    }

    private async Task FinishArrival(TrainingArena arena)
    {
        var arrival = (ReliefArrival)arena.FindChild("ReliefArrival",true,false);
        if (arrival.Playing) Press((Button)arrival.FindChild("SkipArrival",true,false));
        await Until(() => !arrival.Playing && arena.GetNode<HandFan>("%Hand").DealProgress >= 1, "漫画入场收束");
    }

    private async Task Inspect(TrainingArena arena, string buttonName, string dialogName, string shot)
    {
        var button = arena.FindChild(buttonName, true, false) as Button
            ?? throw new InvalidOperationException($"未找到入口 {buttonName}");
        Check(arena.FindChild(dialogName, true, false) is not AcceptDialog { Visible: true },
            $"{dialogName} 不应自动弹出");
        Press(button);
        await Until(() => arena.FindChild(dialogName, true, false) is AcceptDialog { Visible: true }, dialogName);
        var dialog = (AcceptDialog)arena.FindChild(dialogName, true, false);
        await Shot(shot);
        if (dialog.IsEmbedded() && _shots != null)
        {
            var bounds = arena.GetViewport().GetVisibleRect();
            Check(dialog.Position.Y >= 0 && dialog.Position.Y + dialog.Size.Y <= bounds.Size.Y,
                $"{dialogName} 操作栏超出窗口 {dialog.Position} {dialog.Size} {bounds.Size}");
        }
        if (dialog is ReliefGuide guide)
        {
            var heroes = (Button)guide.FindChild("Page5",true,false);
            heroes.ButtonPressed = true;
            Press(heroes);
            await Frame();
            var heroText = (RichTextLabel)guide.FindChild("GuideText",true,false);
            var iron = arena.content.heroes.Single(h=>h.id.ToString()=="hero_role_1");
            var displayed = heroText.GetParsedText();
            Check(displayed.Contains(iron.SkillName(0)) && displayed.Contains(iron.SkillText(0,iron.initial_star)),
                "手册技能说明未同步正式英雄定义");
            await Shot("guide-current-heroes");
            var cards = (Button)guide.FindChild("Page8",true,false);
            cards.ButtonPressed = true;
            Press(cards);
            await Frame();
            Check(guide.FindChild("GuideCards",true,false) is ScrollContainer { Visible:true } &&
                guide.FindChild("TA-006",true,false) is PanelContainer { Visible:true },"牌册应展示本战真实锦囊");
            await Shot("guide-cards");
            var tips = (CheckBox)guide.FindChild("ReliefHints", true, false);
            tips.ButtonPressed = false;
            Check(!guide.ShowHints && arena.FindChild("ReliefOpeningMarker",true,false) is Control { Visible:false }
                && arena.FindChild("ReliefTutor",true,false) is Label { Visible:false }
                && arena.FindChild("ReliefObjective",true,false) is Label { Visible:true },
                "关闭教学后应撤下操作提示和金色标记，保留战斗目标");
            tips.ButtonPressed = true;
            Check(guide.ShowHints && arena.FindChild("ReliefOpeningMarker",true,false) is Control { Visible:true },
                "重开教学后应重新标记起手牌");
        }
        dialog.Hide();
        await Frame();
    }

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        for (var i = 0; i < 3; i++) await Frame();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var result = image.SavePng(Path.Combine(_shots, name + ".png"));
        Check(result == Error.Ok, $"{name} 截图失败，错误码 {result}");
    }

    private async Task<T> Scene<T>() where T : Node
    {
        await Until(() => GetTree().CurrentScene is T, typeof(T).Name);
        return (T)GetTree().CurrentScene;
    }

    private async Task Until(Func<bool> ready, string operation)
    {
        var end = Time.GetTicksMsec() + 15_000;
        while (!ready())
        {
            Check(Time.GetTicksMsec() < end, $"等待 {operation} 超时");
            await Frame();
        }
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"按钮不可操作 {button.Name}");
        button.EmitSignal(Button.SignalName.Pressed);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
