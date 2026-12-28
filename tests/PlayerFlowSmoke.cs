using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class PlayerFlowSmoke : Node
{
    public override void _Ready() => CallDeferred(nameof(Run));

    private async void Run()
    {
        var tree = GetTree();
        Reparent(tree.Root);
        const string profileVariable = "RULE_EVOLUTION_PROFILE_PATH";
        var originalProfile = System.Environment.GetEnvironmentVariable(profileVariable);
        var profile = Directory.CreateTempSubdirectory("rule-evolution-player-flow-");
        var originalScale = Engine.TimeScale;
        var exitCode = 0;
        try
        {
            System.Environment.SetEnvironmentVariable(profileVariable, profile.FullName);
            Check(ReliefProgress.Complete("北门覆灭"), "学院战役与挑战测试需要已走完第一章的档案");
            Engine.TimeScale = 5;
            if (OS.GetCmdlineUserArgs().Contains("--team-only")) SceneRouter.Instance.ReturnTo(SceneRouter.Scenes.MainMenu);
            else
            {
                await PlayStory();
                await PlayChallenges();
            }
            await PlaySelectedTeam();
            // 返回主菜单刚启动了循环曲，等音频线程消费停止请求后再退出。
            AudioManager.Instance.StopMusic();
            // --fixed-fps 会比音频线程跑得快，给实际音频线程留出停播时间。
            OS.DelayMsec(100);
            AudioManager.Instance.QueueFree();
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GD.Print("PLAYER_FLOW_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError("PLAYER_FLOW_SMOKE_FAILED: " + error);
            exitCode = 1;
        }
        finally
        {
            Engine.TimeScale = originalScale;
            System.Environment.SetEnvironmentVariable(profileVariable, originalProfile);
            profile.Delete(recursive: true);
            tree.Quit(exitCode);
        }
    }

    private async Task PlaySelectedTeam()
    {
        var router = SceneRouter.Instance;
        var menu = await Scene<MainMenu>();
        Press(menu.GetNode<Button>("PrepareButton"));
        var decks = await Scene<DeckSelect>();
        Press((Button)decks.FindChild("Copy_starter", true, false));
        var editor = await Scene<DeckEdit>();
        Check(editor.FindChild("TrainingOpponentPicker", true, false) == null, "卡组编辑不应包含训练对手设置");
        Press((Button)editor.FindChild("EditTeam", true, false));
        var grid = editor.GetNode<GridContainer>("%CardGrid");
        var save = editor.GetNode<Button>("%StartButton");
        Button Hero(int number) => grid.GetNode<Button>($"Hero{number}");
        Press(Hero(8));
        Check(!Hero(8).ButtonPressed && !save.Disabled, "阵容已满时不应自动替换或变成五人");
        for (int i = 1; i <= 4; i++)
        {
            Press(Hero(i));
            Check(save.Disabled && !Hero(i).ButtonPressed, "阵容不足四人时不应允许保存");
            Press(Hero(i + 4));
            Check(!save.Disabled && Hero(i + 4).ButtonPressed, "候补未能加入编队");
        }
        Press(save);
        decks = await Scene<DeckSelect>();
        var cards = CardCatalog.Load();
        var custom = DeckPresetStore.All(cards).Single(deck => deck.Id != DeckPresetStore.StarterId);
        string[] team = ["hero_role_5", "hero_role_6", "hero_role_7", "hero_role_8"];
        Check(custom.HeroIds.SequenceEqual(team), "复制并编辑卡组后未保存新阵容");
        Press((Button)decks.FindChild($"Use_{custom.Id}", true, false));
        Press((Button)decks.FindChild("BackButton", true, false));
        menu = await Scene<MainMenu>();
        Press(menu.GetNode<Button>("StartButton"));
        Press((await Scene<ModeSelect>()).GetNode<Button>("%TrainingButton"));
        var prepare = await Scene<PrepareUi>();
        Press((Button)prepare.FindChild("EditTeam", true, false));
        grid = prepare.GetNode<GridContainer>("%CardGrid");
        Check(Hero(8).ButtonPressed && !Hero(1).ButtonPressed, "备战页没有恢复所选卡组的四位英雄");
        var start = prepare.GetNode<Button>("%StartButton");
        Press(Hero(7));
        Check(start.Disabled, "备战页允许缺员开战");
        Press(Hero(2));
        Press(start);
        var arena = await Scene<TrainingArena>();
        await Until(() => !router.IsTransitioning, "新编队训练转场");
        var opening = arena.CaptureSave();
        string[] mixed = ["hero_role_5", "hero_role_6", "hero_role_8", "hero_role_2"];
        Check(opening.PlayerHeroBagIds.SequenceEqual(mixed) && opening.EnemyHeroBagIds.SequenceEqual(mixed) &&
            opening.SelectedHeroIds.SequenceEqual(mixed) && DeckPresetStore.Active(cards).HeroIds.SequenceEqual(mixed),
            "战前换人没有进入训练场、AI 镜像或出战预设");
        Press(arena.GetNode<Button>("%HeroBag"));
        var reserve = arena.GetNode<Container>("%HeroList").GetChildren().OfType<HeroReserveButton>().Single(item => item.Hero.State.Id == mixed[0]);
        Press(reserve);
        var slot = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0);
        slot.Activate();
        await Until(() => slot.Unit?.Id == mixed[0] && !arena.GetNode<Button>("%SettingsButton").Disabled, "新英雄部署");
        var path = Path.Combine(PlayerDataFile.Folder, "team-roundtrip.json");
        Check(GameSaveManager.WriteSaveFile(path, arena.CaptureSave()), "写入编队战局失败");
        GameSaveManager.SelectedHeroIds.Clear();
        GameSaveManager.Instance.PendingSave = GameSaveManager.ReadSaveFile(path);
        GameSaveManager.Instance.ResumePendingSave = true;
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        await Scene<MainMenu>();
        router.ReturnTo(SceneRouter.Scenes.Battle);
        arena = await Scene<TrainingArena>();
        var restored = arena.CaptureSave();
        Check(restored.PlayerSlots[0]?.DefinitionId == mixed[0] && restored.PlayerHeroBagIds.SequenceEqual(mixed.Skip(1)) &&
            restored.SelectedHeroIds.SequenceEqual(mixed), "续战没有分别恢复部署、待命和原始出战名单");
        arena.ResetTraining();
        Check(arena.CaptureSave().PlayerHeroBagIds.SequenceEqual(mixed), "续战重开未恢复最初四人");
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        await Scene<MainMenu>();
        GD.Print("[PASS] 八选四、复制卡组、战前换人、镜像训练、部署与读档重开");
        await PlayTrainingOpponents(mixed, team);
    }

    private async Task PlayTrainingOpponents(string[] playerTeam, string[] newTeam)
    {
        var router = SceneRouter.Instance;
        var catalog = TrainingContent.Catalog();
        foreach (var selection in new[] { TrainingOpponent.Lineup.Original, TrainingOpponent.Lineup.New,
                     TrainingOpponent.Lineup.Random, TrainingOpponent.Lineup.Mirror })
        {
            Press((await Scene<MainMenu>()).GetNode<Button>("StartButton"));
            Press((await Scene<ModeSelect>()).GetNode<Button>("%TrainingButton"));
            var prepare = await Scene<PrepareUi>();
            var picker = (OptionButton)prepare.FindChild("TrainingOpponentPicker", true, false);
            Check(picker.ItemCount == 4 && picker.GetSelectedId() == (int)TrainingOpponent.Lineup.Mirror,
                "新进入自由训练时应恢复默认同阵容");
            if (selection != TrainingOpponent.Lineup.Mirror)
            {
                var index = picker.GetItemIndex((int)selection);
                picker.Select(index);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            }
            var expected = selection switch
            {
                TrainingOpponent.Lineup.Original => catalog.TeamIds().ToArray(),
                TrainingOpponent.Lineup.New => newTeam,
                TrainingOpponent.Lineup.Random => TrainingOpponent.Resolve(catalog, catalog.ResolveTeam(playerTeam))
                    .Select(hero => hero.id.ToString()).ToArray(),
                _ => playerTeam
            };
            Check(catalog.IsValidTeam(expected), "训练对手应包含四个不同的英雄");
            var summary = prepare.GetNode<Label>("%DeckValidation");
            var opponents = catalog.ResolveTeam(expected).ToArray();
            Check(summary.MouseFilter != Control.MouseFilterEnum.Ignore && summary.TooltipText.Length > 0 &&
                summary.Text.Contains("敌方" + BattleRules.FormationText(BattleRules.FormationDamage(opponents))),
                "备战页未更新敌方阵容加成或无法悬停查看说明");
            if (selection != TrainingOpponent.Lineup.Mirror)
                Check(opponents.All(hero => picker.TooltipText.Contains(hero.display_name)), "对手提示应列出实际出战的四名英雄");
            Press(prepare.GetNode<Button>("%StartButton"));
            var arena = await Scene<TrainingArena>();
            await Until(() => !router.IsTransitioning, "训练对手加载");
            var opening = arena.CaptureSave();
            Check(opening.PlayerHeroBagIds.SequenceEqual(playerTeam) && opening.EnemyHeroBagIds.SequenceEqual(expected),
                $"训练对手未按选项出战或影响我方阵容 {selection}");
            TrainingOpponent.Restore(catalog, []);
            Check(!TrainingOpponent.Capture().Any(), "旧档不能继承上一局的临时对手");
            TrainingOpponent.Restore(catalog, opening.TrainingOpponentIds);
            arena.ResetTraining();
            Check(arena.CaptureSave().EnemyHeroBagIds.SequenceEqual(expected), "同局重开后不应改变对手");
            router.ReturnTo(SceneRouter.Scenes.MainMenu);
            await Scene<MainMenu>();
        }
        GD.Print("[PASS] 训练对手原四人、新四人、随机四人、重开稳定及重新进入恢复同阵容");
    }

    private async Task PlayStory()
    {
        var router = SceneRouter.Instance;
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        var menu = await Scene<MainMenu>();
        var map = await OpenFirstCampaign(menu);
        Press(map.GetNode<Button>("%Stage2"));
        Check(map.GetNode<Button>("%PrepareButton").Disabled, "新故事档案不应提前解锁第二关");
        var chapterPicker = map.GetNode<OptionButton>("%ChapterPicker");
        chapterPicker.Select(1);
        chapterPicker.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
        Check(map.GetNode<Button>("%Stage4").Visible && map.GetNode<Button>("%PrepareButton").Disabled,
            "新故事档案不应提前解锁第二章");

        var cleared = 0;
        foreach (var stage in StoryRun.Stages)
        {
            chapterPicker = map.GetNode<OptionButton>("%ChapterPicker");
            if (chapterPicker.Selected != stage.ChapterId - 1)
                chapterPicker.EmitSignal(OptionButton.SignalName.ItemSelected, stage.ChapterId - 1);
            Press(map.GetNode<Button>($"%Stage{stage.Id}"));
            Press(map.GetNode<Button>("%PrepareButton"));
            var prepare = await Scene<PrepareUi>();
            Check(prepare.FindChild("TrainingOpponentPicker", true, false) == null, "故事关卡不应允许替换敌方");
            Press(prepare.GetNode<Button>("%StartButton"));
            await Scene<LoadingUi>();
            var arena = await Scene<TrainingArena>();
            await Until(() => !router.IsTransitioning, "加载转场完成");
            Check(StoryRun.CurrentStage?.Id == stage.Id, "所选故事关卡与战斗关卡不一致");
            Check(arena.CaptureSave().SelectedDeckIds.Count == 15, "预设卡组未进入实际对局");
            Check(arena.CaptureSave().EnemySlots.Count(slot => slot is { Hp: > 0 }) == stage.Enemies.Count, "故事敌方阵容未实际加载");
            var result = await WinWithPlayerActions(arena);
            Check(result.Title.Contains("胜利"), $"第 {stage.Id} 关未取得胜利：{result.DialogText}");
            var save = StoryRun.ReadSlot(1);
            cleared++;
            Check(save?.ClearedStages.Count == cleared && save.ClearedStages.Contains(stage.Id), $"第 {stage.Id} 关胜利未写入档案");
            Check(save?.Merit == StoryRun.Stages.Take(cleared).Sum(s => s.FirstClearPoints), "首通功勋金额不一致");
            GD.Print($"[PASS] 故事第 {stage.Id} 关实际通关，奖励及解锁已写入档案");

            if (stage.Id == 1)
            {
                Press(result.GetOkButton());
                await Until(() => !result.Visible && arena.CaptureSave().Turn == 1, "再次挑战重置对局");
                result = await WinWithPlayerActions(arena);
                Check(result.Title.Contains("胜利") && StoryRun.ReadSlot(1)?.Merit == stage.FirstClearPoints,
                    "重打第一关后首通奖励不应重复发放");
                GD.Print("[PASS] 再次挑战并保留首通奖励记录");
            }

            if (stage.Id == StoryRun.Stages.Count)
            {
                Press(ResultButton(result, "返回主菜单"));
                menu = await Scene<MainMenu>();
                map = await OpenFirstCampaign(menu);
                Check(StoryRun.ReadSlot(1)?.ClearedStages.Count == StoryRun.Stages.Count, "重新打开故事档案后未保留通关进度");
            }
            else
            {
                var useNext = stage.Id == 1 || stage.Id == StoryRun.ChapterFor(stage).LastStageId;
                Press(ResultButton(result, useNext ? "下一关" : "返回关卡"));
                map = await Scene<MapUi>();
                if (useNext) Check(StoryRun.PreviewStage?.Id == stage.Id + 1, "下一关按钮没有预选下一关");
            }
        }
    }

    private async Task PlayChallenges()
    {
        var router = SceneRouter.Instance;
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        var menu = await Scene<MainMenu>();
        Press(menu.GetNode<Button>("StartButton"));
        var modes = await Scene<ModeSelect>();
        Press(modes.GetNode<Button>("%ChallengeButton"));
        var challenges = await Scene<ChallengeUi>();
        for (var i = 0; i < ChallengeRun.Definitions.Count; i++)
        {
            var definition = ChallengeRun.Definitions[i];
            Press(challenges.GetNode<Button>($"%Challenge{i + 1}"));
            Press(challenges.GetNode<Button>("%StartChallenge"));
            var prepare = await Scene<PrepareUi>();
            Check(prepare.FindChild("TrainingOpponentPicker", true, false) == null, "挑战模式不应允许替换敌方");
            Press(prepare.GetNode<Button>("%StartButton"));
            await Scene<LoadingUi>();
            var arena = await Scene<TrainingArena>();
            await Until(() => !router.IsTransitioning, "挑战加载转场完成");
            var battleSave = arena.CaptureSave();
            Check(battleSave.ActionPoints == definition.Rules.PlayerStartingAp &&
                battleSave.PlayerDeck.Hand.Count == definition.Rules.PlayerDraw &&
                battleSave.EnemySlots.Count(slot => slot is { Hp: > 0 }) == definition.Opponents.Count,
                $"挑战 {definition.Name} 的行动点、抽牌或敌人规则没有接入战斗");
            var result = await WinWithPlayerActions(arena);
            var record = ChallengeRun.RecordFor(definition.Id);
            Check(result.Title.Contains("胜利") && record is { Wins: 1, Attempts: 1, Medal: > 0, BestRounds: > 0 },
                $"挑战 {definition.Name} 未打通或未写入纪录：{result.DialogText}");
            GD.Print($"[PASS] 挑战 {definition.Name} 实际通关，奖牌 {ChallengeRun.MedalName(record!.Medal)}，{record.BestRounds} 回合，{record.BestSurvivors} 名存活");
            if (i == 0)
            {
                var balance = PlayerProgress.Read().Supplies;
                Press(result.GetOkButton());
                await Until(() => !result.Visible && arena.CaptureSave().Turn == 1, "挑战重试");
                result = await WinWithPlayerActions(arena);
                var replay = ChallengeRun.RecordFor(definition.Id);
                Check(replay is { Wins: 2 } && replay.Medal == record.Medal && PlayerProgress.Read().Supplies == balance,
                    "重打同一奖牌不应重复发放补给");
            }
            Press(ResultButton(result, "返回模式"));
            challenges = await Scene<ChallengeUi>();
        }

        var sprint = ChallengeRun.Definitions[0];
        Press(challenges.GetNode<Button>("%Challenge1"));
        Press(challenges.GetNode<Button>("%StartChallenge"));
        var sprintPrepare = await Scene<PrepareUi>();
        Press(sprintPrepare.GetNode<Button>("%StartButton"));
        await Scene<LoadingUi>();
        var timeoutArena = await Scene<TrainingArena>();
        await Until(() => !router.IsTransitioning, "限时挑战加载");
        var timeoutResult = await BattleWithPlayerActions(timeoutArena, waitOutTimer: true);
        Check(timeoutResult.Title.Contains("失败") && timeoutResult.DialogText.Contains($"{sprint.Rules.RoundLimit} 回合上限") &&
            ChallengeRun.RecordFor(sprint.Id) is { Wins: 2, Attempts: 3 }, "限时失败必须结算并留下尝试记录");
        Press(ResultButton(timeoutResult, "返回主菜单"));
        await Scene<MainMenu>();
        GD.Print("[PASS] 疾行考核超时失败记录正确");
    }

    private async Task<MapUi> OpenFirstCampaign(MainMenu menu)
    {
        Press(menu.GetNode<Button>("StartButton"));
        var modes = await Scene<ModeSelect>();
        Press(modes.GetNode<Button>("%StoryButton"));
        var levels = await Scene<LevelSelect>();
        Press(levels.GetNode<Button>("%Campaign1"));
        return await Scene<MapUi>();
    }

    private Task<AcceptDialog> WinWithPlayerActions(TrainingArena arena) => BattleWithPlayerActions(arena, waitOutTimer: false);

    private async Task<AcceptDialog> BattleWithPlayerActions(TrainingArena arena, bool waitOutTimer)
    {
        var result = arena.GetNode<AcceptDialog>("BattleResult");
        var allies = arena.GetNode<HBoxContainer>("%AllyRow").GetChildren().OfType<UnitSlot>().ToArray();
        var enemies = arena.GetNode<HBoxContainer>("%EnemyRow").GetChildren().OfType<UnitSlot>().ToArray();
        var endTurn = arena.GetNode<Button>("%EndTurnButton");
        var settings = arena.GetNode<Button>("%SettingsButton");
        for (var turn = 0; turn < 12 && !result.Visible; turn++)
        {
            if (arena.RequiresHeroDeployment())
            {
                Press(arena.GetNode<Button>("%HeroBag"));
                var choices = arena.GetNode<Container>("%HeroList").GetChildren().OfType<Button>().ToArray();
                var hero = choices.FirstOrDefault(button => button.Text.Contains("荆铁")) ?? choices.First();
                Press(hero);
                var slot = allies.First(s => s.Unit?.Alive != true);
                slot.Activate();
                await Until(() => slot.Unit?.Alive == true && !settings.Disabled, "英雄部署完成");
            }

            if (waitOutTimer)
            {
                var beforeWait = arena.CaptureSave().Turn;
                Press(endTurn);
                await Until(() => result.Visible || (arena.CaptureSave().Turn > beforeWait && !settings.Disabled), "结束回合等待倒计时");
                continue;
            }

            var damageCard = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>()
                .FirstOrDefault(tile => !tile.Disabled && tile.Card.Definition.handler_key == "DEAL_DAMAGE");
            if (damageCard != null && enemies.Where(s => s.Unit is { Alive: true, CardTargetable: true }).OrderBy(s => s.Unit!.Hp).FirstOrDefault() is { } cardTarget)
            {
                Press(damageCard);
                cardTarget.Activate();
                cardTarget.Activate();
                await Until(() => result.Visible || !settings.Disabled, "主动伤害锦囊结算");
            }

            foreach (var attacker in allies.Where(s => s.Unit is { Alive: true, CanAttack: true, HasAttackedThisTurn: false }).OrderByDescending(s => s.Unit!.Attack))
            {
                if (result.Visible || arena.CaptureSave().ActionPoints <= 0) break;
                var target = enemies.Where(s => s.Unit?.Alive == true).OrderBy(s => s.Unit!.Hp).FirstOrDefault();
                if (target == null) break;
                attacker.Activate();
                target.Activate();
                target.Activate();
                await Until(() => result.Visible || !settings.Disabled, "攻击与反伤结算");
            }

            if (result.Visible) break;
            var previousTurn = arena.CaptureSave().Turn;
            Press(endTurn);
            await Until(() => result.Visible || (arena.CaptureSave().Turn > previousTurn && !settings.Disabled), "敌方行动结束并开始新回合");
        }
        Check(result.Visible, "对局未在预期回合内结算");
        Check(endTurn.Disabled, "战斗结算后仍允许结束回合");
        return result;
    }

    private static Button ResultButton(AcceptDialog result, string text) => result.FindChildren("*", "Button", true, false)
        .OfType<Button>().First(button => button.Text.Contains(text));

    private async Task<T> Scene<T>() where T : Node
    {
        await Until(() => GetTree().CurrentScene is T, $"进入 {typeof(T).Name}");
        return (T)GetTree().CurrentScene;
    }

    private async Task Until(Func<bool> condition, string description)
    {
        var deadline = Time.GetTicksMsec() + 10_000;
        while (!condition())
        {
            if (Time.GetTicksMsec() >= deadline) throw new InvalidOperationException($"超时：{description}");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"按钮不可操作：{button.Name} {button.Text}");
        button.EmitSignal(Button.SignalName.Pressed);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
