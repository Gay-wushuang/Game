using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class ArenaSmoke : Node
{
    private const string ProfileVariable = "RULE_EVOLUTION_PROFILE_PATH";
    public override void _Ready() => CallDeferred(nameof(Run));

    private async void Run()
    {
        var tree = GetTree();
        Reparent(tree.Root);
        var profile = Directory.CreateTempSubdirectory("rule-evolution-arena-");
        var previous = System.Environment.GetEnvironmentVariable(ProfileVariable);
        var scale = Engine.TimeScale;
        var code = 0;
        try
        {
            System.Environment.SetEnvironmentVariable(ProfileVariable, profile.FullName);
            Verify(ReliefProgress.Complete("北门覆灭"), "竞技场测试需要已走完第一章的档案");
            Engine.TimeScale = 8;
            await PlayArena();
            // 最后一场可能刚切换到战斗高潮曲。退出前让音频线程处理已卸载场景的停播请求。
            AudioManager.Instance.QueueFree();
            await Frame();
            OS.DelayMsec(100); // 让真实的音频线程处理停播，固定帧率下场景时钟可能快于音频线程。
            await ToSignal(tree.CreateTimer(0.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GD.Print("ARENA_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError($"ARENA_SMOKE_FAILED: {error}");
            code = 1;
        }
        finally
        {
            Engine.TimeScale = scale;
            System.Environment.SetEnvironmentVariable(ProfileVariable, previous);
            profile.Delete(recursive: true);
            tree.Quit(code);
        }
    }

    private async Task PlayArena()
    {
        var router = SceneRouter.Instance;
        router.ReturnTo(SceneRouter.Scenes.MainMenu);
        Press((await WaitScene<MainMenu>()).GetNode<Button>("StartButton"));
        Press((await WaitScene<ModeSelect>()).GetNode<Button>("%ArenaButton"));
        var page = await WaitScene<ArenaUi>();
        var enter = FindButton(page, "EnterArena");
        Press(FindButton(page, "Opponent_moon"));
        Verify(enter.Disabled, "未晋级应锁定第二支对手队伍");
        Press(FindButton(page, "Opponent_wind"));
        Press(enter);
        Press((await WaitScene<PrepareUi>()).GetNode<Button>("%StartButton"));
        var arena = await WaitScene<TrainingArena>();
        await WaitUntil(() => !router.IsTransitioning, "转场完成");
        Verify(arena.CaptureSave().EnemyHeroBagIds.SequenceEqual(["hero_role_2"]), "竞技场加载了不正确的后备阵容");
        Verify(arena.CaptureSave().EnemySlots.First()?.DefinitionId == "hero_role_3", "竞技对手没有按预告的英雄首发");
        var result = await WinMatch(arena);
        Verify(result.Title == "胜利", result.DialogText);
        Verify(ArenaLadder.Read() is { Rating: 26, Wins: 1 }, "首次竞技胜利未正确发放积分");
        Press(result.GetOkButton());
        await WaitUntil(() => !result.Visible && !arena.GetNode<Button>("%SettingsButton").Disabled, "再次挑战");
        result = await WinMatch(arena);
        Verify(result.Title == "胜利", result.DialogText);
        var profile = ArenaLadder.Read();
        Verify(profile is { Rating: 54, Wins: 2, Streak: 2, PeakRating: 54 }, "竞技连胜或晋级未记入档案");
        Press(result.FindChildren("*", "Button", true, false).OfType<Button>().First(button => button.Text == "返回模式"));
        page = await WaitScene<ArenaUi>();
        Press(FindButton(page, "Opponent_moon"));
        Verify(!FindButton(page, "EnterArena").Disabled, "晋级后未开放月环卫队");
        var trainingReward = PlayerProgress.Read().Supplies;
        Verify(trainingReward > 0, "竞技结果缺少养成奖励");

        var sample = new ScenarioReport(BattleOutcome.EnemyVictory, 8, 120, 2);
        ArenaLadder.Record(ArenaLadder.Opponents[1], sample);
        profile = ArenaLadder.Read();
        Verify(profile is { Rating: 40, Losses: 1, Streak: 0 }, "失败扣分与连胜清零不正确");
        Verify(ArenaLadder.IsUnlocked(profile, ArenaLadder.Opponents[1]), "历史晋级资格应保留");

        for (var index = 1; index < ArenaLadder.Opponents.Count; index++)
        {
            var opponent = ArenaLadder.Opponents[index];
            var target = index + 1 < ArenaLadder.Opponents.Count
                ? ArenaLadder.Opponents[index + 1].UnlockAt : ArenaLadder.TargetRating;
            for (var game = 0; ArenaLadder.Read().Rating < target && game < 3; game++)
            {
                Press(FindButton(page, $"Opponent_{opponent.Id}"));
                Press(FindButton(page, "EnterArena"));
                Press((await WaitScene<PrepareUi>()).GetNode<Button>("%StartButton"));
                arena = await WaitScene<TrainingArena>();
                await WaitUntil(() => !router.IsTransitioning, "竞技转场完成");
                result = await WinMatch(arena);
                if (result.Title != "胜利") GD.Print(arena.GetNode<RichTextLabel>("%LogText").Text);
                Verify(result.Title == "胜利", $"{opponent.Name} 未通关：{result.DialogText}");
                GD.Print($"[PASS] 竞技场击败{opponent.Name}，当前 {ArenaLadder.Read().Rating} 分");
                Press(result.FindChildren("*", "Button", true, false).OfType<Button>().First(button => button.Text == "返回模式"));
                page = await WaitScene<ArenaUi>();
            }
            Verify(ArenaLadder.Read().Rating >= target, $"{opponent.Name} 晋级目标尚未达到");
        }
    }

    private async Task<AcceptDialog> WinMatch(TrainingArena arena)
    {
        var result = arena.GetNode<AcceptDialog>("BattleResult");
        var allies = arena.GetNode<HBoxContainer>("%AllyRow").GetChildren().OfType<UnitSlot>().ToArray();
        var enemies = arena.GetNode<HBoxContainer>("%EnemyRow").GetChildren().OfType<UnitSlot>().ToArray();
        var settings = arena.GetNode<Button>("%SettingsButton");
        var endTurn = arena.GetNode<Button>("%EndTurnButton");
        for (var round = 0; round < 21 && !result.Visible; round++)
        {
            if (arena.RequiresHeroDeployment())
            {
                Press(arena.GetNode<Button>("%HeroBag"));
                var heroes = arena.GetNode<Container>("%HeroList").GetChildren().OfType<Button>().ToArray();
                var firstChoice = BattleScenarioSession.Current?.RewardKey == "crown" && round == 0 ? "1" : "2";
                Press(heroes.FirstOrDefault(button => button.Text.StartsWith(firstChoice)) ?? heroes[0]);
                var empty = allies.First(slot => slot.Unit?.Alive != true);
                empty.Activate();
                await WaitUntil(() => empty.Unit?.Alive == true && !settings.Disabled, "部署英雄");
            }

            foreach (var handler in new[] { "TRUE_DAMAGE", "DEAL_DAMAGE", "FLAME_MARK" })
            {
                var card = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>()
                    .FirstOrDefault(tile => !tile.Disabled && tile.Card.Definition.handler_key == handler);
                var target = enemies.Where(slot => slot.Unit is { Alive: true, CardTargetable: true }).MinBy(slot => slot.Unit!.Hp);
                if (card == null || target == null || card.Card.CurrentCost() > arena.CaptureSave().ActionPoints || result.Visible) continue;
                Press(card);
                if (handler == "FLAME_MARK")
                {
                    if (allies.FirstOrDefault(slot => slot.Unit?.Alive == true) is not { } caster) continue;
                    caster.Activate();
                }
                target.Activate();
                target.Activate();
                await WaitUntil(() => !settings.Disabled, "伤害锦囊结算");
                await Frame();
            }
            foreach (var handler in new[] { "HEAL_PERCENT", "APPLY_SHIELD", "EXTRA_ATTACK_BUFF" })
            {
                var card = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>()
                    .FirstOrDefault(tile => !tile.Disabled && tile.Card.Definition.handler_key == handler);
                var target = allies.Where(slot => slot.Unit is { Alive: true, HasAttackedThisTurn: false })
                    .OrderByDescending(slot => slot.Unit!.Attack).FirstOrDefault();
                if (card == null || target == null || result.Visible || arena.CaptureSave().ActionPoints <= card.Card.CurrentCost()) continue;
                if (handler == "HEAL_PERCENT" && target.Unit!.Hp * 4 > target.Unit.MaxHp * 3) continue;
                Press(card);
                target.Activate();
                target.Activate();
                await WaitUntil(() => !settings.Disabled, "支援锦囊结算");
                await Frame();
            }
            var shieldTrap = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>()
                .FirstOrDefault(tile => !tile.Disabled && tile.Card.Definition.handler_key is "CANCEL_DAMAGE" or "REVIVE_WITH_PENALTY");
            if (shieldTrap != null && !result.Visible && shieldTrap.Card.CurrentCost() < arena.CaptureSave().ActionPoints
                && arena.CaptureSave().Passives.Count(passive => passive.OwnerId == "player") < BattleState.PassiveGateCapacity)
            {
                Press(shieldTrap);
                Press(shieldTrap);
                await WaitUntil(() => !settings.Disabled, "伏牌设置");
                await Frame();
            }
            foreach (var attacker in allies.Where(slot => slot.Unit is { Alive: true, CanAttack: true })
                .OrderByDescending(slot => slot.Unit!.Attack))
            {
                while (attacker.Unit is { Alive: true } unit && (!unit.HasAttackedThisTurn || unit.ExtraAttacksRemaining > 0)
                    && !result.Visible && arena.CaptureSave().ActionPoints > 0)
                {
                    var target = enemies.Where(slot => slot.Unit?.Alive == true)
                        .MinBy(slot => slot.Unit!.Hp + slot.Unit.ShieldPoints - (BattleRules.GetRelation(unit.Type, slot.Unit.Type) == "克制" ? 12 : 0));
                    if (target == null) break;
                    var ap = arena.CaptureSave().ActionPoints;
                    attacker.Activate();
                    target.Activate();
                    target.Activate();
                    await WaitUntil(() => !settings.Disabled, "普通攻击结算");
                    await Frame();
                    if (ap == arena.CaptureSave().ActionPoints) break;
                }
            }
            if (result.Visible || endTurn.Disabled) break;
            var before = arena.CaptureSave().Turn;
            Press(endTurn);
            await WaitUntil(() => result.Visible || (arena.CaptureSave().Turn > before && !settings.Disabled), "敌方行动完成");
        }
        await WaitUntil(() => result.Visible, "竞技胜负结算");
        return result;
    }

    private async Task<T> WaitScene<T>() where T : Node
    {
        await WaitUntil(() => GetTree().CurrentScene is T, $"进入 {typeof(T).Name}");
        return (T)GetTree().CurrentScene;
    }

    private async Task WaitUntil(Func<bool> check, string description)
    {
        var deadline = Time.GetTicksMsec() + 10_000;
        while (!check())
        {
            if (Time.GetTicksMsec() >= deadline) throw new InvalidOperationException($"超时：{description}");
            await Frame();
        }
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static Button FindButton(Node root, string name) => (Button)root.FindChild(name, true, false)!;
    private static void Press(Button button)
    {
        Verify(button.IsVisibleInTree() && !button.Disabled, $"按钮不可操作：{button.Name}");
        button.EmitSignal(Button.SignalName.Pressed);
    }
    private static void Verify(bool test, string message) { if (!test) throw new InvalidOperationException(message); }
}
