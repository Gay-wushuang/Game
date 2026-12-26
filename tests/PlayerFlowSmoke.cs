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
            Engine.TimeScale = 5;
            await PlayStory();
            await PlayChallenges();
            // 返回主菜单刚启动了循环曲，等音频线程消费停止请求后再退出。
            AudioManager.Instance.StopMusic();
            await ToSignal(tree.CreateTimer(0.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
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
                var choices = arena.GetNode<VBoxContainer>("%HeroList").GetChildren().OfType<Button>().ToArray();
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
