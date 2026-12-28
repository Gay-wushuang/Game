using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

public partial class TrainingArenaSmoke : Node
{
    public override async void _Ready()
    {
        try { await Run(); GD.Print("CSHARP_TRAINING_ARENA_SMOKE_OK"); GetTree().Quit(0); }
        catch (Exception e) { GD.PushError("CSHARP_SMOKE_FAILED: " + e); GetTree().Quit(1); }
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private async Task Run()
    {
        BattleOutcomeTest.Run();
        BattleSaveFileTest.Run();

		var catalog = CardCatalog.Load(); var selectedIds = catalog.Where(card => card.card_kind == CardDefinition.CardKind.Active).Take(10).Concat(catalog.Where(card => card.card_kind == CardDefinition.CardKind.Passive).Take(5)).Select(card => card.id.ToString()).ToList();
		GameSaveManager.SelectedDeckIds.Clear(); GameSaveManager.SelectedDeckIds.AddRange(selectedIds);
		var prepare = GD.Load<PackedScene>("res://scenes/prepare_ui.tscn").Instantiate<PrepareUi>(); AddChild(prepare); await Frame(); await Frame();
        var count = prepare.GetNode<Label>("%DeckCount");
        var grid = prepare.GetNode<GridContainer>("%CardGrid");
        Check(count.Text.Contains("主动锦囊") && count.Text.Contains("主动 10/10") && count.Text.Contains("被动 5/5"), "备战页没有显示类别及10主动/5被动计数");
        Check(grid.GetChildCount() == CardCatalog.ExpectedActiveCount, "主动锦囊页没有一次加载全部真实卡牌");
        Check(prepare.GetNode<ScrollContainer>("%CardScroll").VerticalScrollMode == ScrollContainer.ScrollMode.Auto, "卡牌分类内部没有启用滚轮纵向滚动");
        prepare.GetNode<Button>("%PrevButton").EmitSignal(Button.SignalName.Pressed);
        await Frame(); await Frame();
        Check(count.Text.Contains("英雄卡") && grid.GetChildCount() == 8 &&
            grid.GetChildren().OfType<Button>().Count(button => button.ButtonPressed) == 4, "英雄卡应展示八名候选和当前四名出战英雄");
        prepare.GetNode<Button>("%NextButton").EmitSignal(Button.SignalName.Pressed);
        await Frame(); await Frame();
        Check(count.Text.Contains("被动锦囊") && grid.GetChildCount() == CardCatalog.ExpectedPassiveCount, "没有加载全部被动锦囊");
        prepare.QueueFree(); await Frame();
		var levelSelect = GD.Load<PackedScene>("res://scenes/level_select.tscn").Instantiate<LevelSelect>(); AddChild(levelSelect); await Frame(); Check(levelSelect.GetNode<Button>("%Save1Save").Text == "读取" && levelSelect.GetNode<ConfirmationDialog>("%DeleteConfirm") != null, "存档槽没有改为读取/删除及二次确认"); levelSelect.QueueFree(); await Frame();
        
        var arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>(); AddChild(arena); await Frame(); await Frame();
        Check(arena.content.heroes.Select(hero => hero.character_number).SequenceEqual(Enumerable.Range(1, 8)) &&
            arena.content.heroes.All(hero => hero.id.ToString() == $"hero_role_{hero.character_number}"), "英雄库必须按编号收录八人");
        var opening = arena.CaptureSave();
        Check(opening.PlayerHeroBagIds.SequenceEqual(["hero_role_1", "hero_role_2", "hero_role_3", "hero_role_4"])
            && opening.EnemyHeroBagIds.SequenceEqual(opening.PlayerHeroBagIds), "普通训练默认应镜像原四人");
        var vanguard = arena.content.heroes[0];
        Check(vanguard.display_name == "荆铁" && vanguard.max_hp == 150 && vanguard.attack == 10, "荆铁名称或基础数值错误");
        Check(vanguard.skill_1_text.Contains("全体友方") && vanguard.skill_1_text.Contains("2回合") && vanguard.skill_cooldown == 4, "荆铁嘲讽描述或冷却错误");
        CheckBattlePortraits(arena.content);
        arena.GetNode<CheckButton>("%TestMode").ButtonPressed = true;
        arena.GetNode<Button>("%OpenTestEditor").EmitSignal(Button.SignalName.Pressed);
        await Frame();
        arena.GetNode<OptionButton>("%Category").Select(2);
        arena.GetNode<OptionButton>("%Category").EmitSignal(OptionButton.SignalName.ItemSelected, 2);
        await Frame();
        var heroTargets = arena.GetNode<OptionButton>("%Target");
        Check(heroTargets.ItemCount == 8, "训练编辑器应能检查全部英雄");
        string[] identities = ["1 · 荆铁 · 先锋", "2 · 椿偶 · 刺客", "3 · 影翎 · 斥候", "4 · 神无月 · 祭司"];
        for (int i = 0; i < identities.Length; ++i)
            Check(heroTargets.GetItemText(i) == identities[i], $"英雄编号、名称或职业与立绘不符 {identities[i]}");
        arena.GetNode<AcceptDialog>("%TestEditorDialog").Hide();
        Check(arena.content.cards.Count == CardCatalog.V2ExpectedCount && arena.content.cards.Select(c => c.id.ToString()).Distinct().Count() == CardCatalog.V2ExpectedCount, "组件化锦囊目录未完整加载");
        Check(arena.content.cards.Count(c => c.card_kind == CardDefinition.CardKind.Active) == CardCatalog.ExpectedActiveCount && arena.content.cards.Count(c => c.card_kind == CardDefinition.CardKind.Passive) == CardCatalog.ExpectedPassiveCount, "主动/被动锦囊分类错误");
		var initialDeck = arena.CaptureSave(); Check(initialDeck.SelectedDeckIds.Count == 15 && initialDeck.PlayerDeck.Draw.Count + initialDeck.PlayerDeck.Hand.Count == 15, "对局没有使用备战选择的15张锦囊"); Check(JsonSerializer.Deserialize<BattleSave>(JsonSerializer.Serialize(initialDeck))?.Turn == 1, "对局存档无法完成JSON往返");
		Check(arena.GetNode<Button>("%CatalogButton").Text.Contains("15") && arena.GetNode<Button>("%CatalogButton").TooltipText.Contains("本场锦囊总览 · 15"), "战斗HUD把30张主卡池错误显示为本场锦囊总数");
        Check(arena.content.cards.All(c => c.logic_mode == "LUA") && arena.content.cards.Select(c => c.lua_script).Distinct().Count() == CardCatalog.V2ExpectedCount, "卡牌没有全部使用独立Lua入口");
        CardSemanticValidator.Validate(arena.content.cards);
        CardDefectRegressionTest.Run(arena.content.cards);
        ExpansionCardRegressionTest.Run(arena.content.cards);
        ActiveP0Regression.Run();
        PassiveP0Regression.Run();
        ReadabilityP0Regression.Run();
        using (var resolver = new CardResolver()) { Check(resolver.LuaAvailable, "Lua GDExtension未加载"); Check(resolver.ValidateSandboxIsolation(out var isolationError), "Lua沙盒隔离失败：" + isolationError); }
        var variableDefinition = arena.content.cards.First(c => c.id.ToString() == "card_exhaustive_scheme"); var sampleDefinition = arena.content.cards.First(c => c != variableDefinition);
        Check(variableDefinition.cost_mode == "VARIABLE_AP" && new CardInstance(variableDefinition).CurrentCost(4, 5) == 4, "V2变量费用没有固定取当前全部AP");
        using (var validator = new CardResolver()) foreach (var definition in arena.content.cards) Check(validator.ValidateLua(definition.lua_script, out var validationError), $"{definition.display_name} Lua语法检查失败：{validationError}");
        var ownerDeck = new DeckState(); var originalDeck = new DeckState(); var ownershipBattle = new BattleState(ownerDeck, originalDeck, 11); ownerDeck.Setup([], "player"); originalDeck.Setup([], "ai"); var enemyOriginal = new CardInstance(sampleDefinition, "ai") { Zone = CardInstance.ZoneKind.Hand }; originalDeck.Hand.Add(enemyOriginal); var stealDefinition = arena.content.cards.First(c => c.handler_key == "STEAL_TEMPORARY"); var stealCard = new CardInstance(stealDefinition); var stealContext = new CardExecutionContext { State = ownershipBattle, Card = stealCard, OwnerDeck = ownerDeck, OpponentDeck = originalDeck, Log = _ => { } }; Check(new CardApi(stealContext).StealRandomOpponentCard() && originalDeck.DiscardPile.Contains(enemyOriginal) && ownerDeck.Hand.Single().IsTemporaryCopy && ownerDeck.Hand.Single().CurrentCost() == 0, "V2拿来主义没有弃置敌方原牌并生成0费临时复制");
        var rabbitDefinition = arena.content.cards.First(c => c.handler_key == "SUMMON_DELAYED_RABBIT"); var rabbitCard = new CardInstance(rabbitDefinition); ownershipBattle.CurrentPassiveEvent = new PassiveEventContext { EventKey = "ENEMY_SLOT_EMPTY", SubjectOwnerId = "ai", SubjectSlotIndex = 0 }; new CardApi(new CardExecutionContext { State = ownershipBattle, Card = rabbitCard, OwnerDeck = ownerDeck, OpponentDeck = originalDeck, Log = _ => { } }).SummonDelayedRabbit(); Check(ownershipBattle.PendingSummons.Single().Unit is { Hp: 30, Attack: 0, CanAttack: false, CanRetaliate: false, CardTargetable: false, CountsForOutcome: false, TriggersHeroDeath: false }, "V2兔子正式数值或交互标记错误");
        var passiveDefinition = arena.content.cards.First(c => c.handler_key == "CANCEL_DAMAGE"); var passive = new CardInstance(passiveDefinition); Check(ownershipBattle.SetPassive("player", 2, passive), "BattleState伏牌登记失败"); var triggered = new PassiveTriggerResolver().Collect(ownershipBattle, "player", "BEFORE_DAMAGE"); Check(triggered.Count == 1 && triggered[0].SlotIndex == 2, "被动事件解析或位置记录错误");
        var capacityBattle = new BattleState(new DeckState(), new DeckState(), 12);
        Check(capacityBattle.SetPassive("player", 0, new CardInstance(passiveDefinition)) && capacityBattle.SetPassive("player", 1, new CardInstance(passiveDefinition)) && capacityBattle.SetPassive("player", 2, new CardInstance(passiveDefinition)), "战门应允许同一方放置三张伏牌");
        var nextGate = capacityBattle.NextPassiveGateIndex("player"); var fourthPlaced = capacityBattle.SetPassive("player", 3, new CardInstance(passiveDefinition));
        Check(nextGate == -1 && !fourthPlaced, $"战门没有严格限制每方最多三张伏牌：next={nextGate}, fourth={fourthPlaced}, count={capacityBattle.Passives.Count}");
        var lifecycleDeck = new DeckState(); lifecycleDeck.Setup(arena.content.cards.Take(12), "player"); Check(lifecycleDeck.Draw(4).Count == 4, "自身回合开始必须抽四张牌"); Check(lifecycleDeck.Draw(20).Count == 4 && lifecycleDeck.Hand.Count == DeckState.HandLimit, "全局手牌上限必须为8张"); var retained = lifecycleDeck.Hand.ToList(); Check(lifecycleDeck.DiscardRemainingHand() == 8 && retained.All(lifecycleDeck.DiscardPile.Contains) && lifecycleDeck.Hand.Count == 0, "回合结束时未使用手牌必须全部进入弃牌堆");
        var protectedDeck = new DeckState(); protectedDeck.Setup([], "player"); var protectedCard = new CardInstance(sampleDefinition); var expiringCopy = new CardInstance(sampleDefinition) { IsTemporaryCopy = true, ExileAtTurnEnd = true }; protectedDeck.Hand.Add(protectedCard); protectedDeck.Hand.Add(expiringCopy); Check(protectedDeck.DiscardRemainingHand(true) == 0 && protectedDeck.Hand.Single() == protectedCard && protectedDeck.ExilePile.Single() == expiringCopy, "神器2应保留普通手牌，但临时复制仍须在回合结束放逐"); protectedDeck.FinishPlayedCard(protectedCard); var playedCopy = new CardInstance(sampleDefinition) { IsTemporaryCopy = true, ExileAtTurnEnd = true }; protectedDeck.Hand.Add(playedCopy); protectedDeck.FinishPlayedCard(playedCopy); Check(protectedDeck.ExilePile.Contains(playedCopy) && !protectedDeck.DiscardPile.Contains(playedCopy), "临时复制使用后必须立即放逐");
        var guideDefinition = arena.content.cards.First(c => c.handler_key == "DISCARD_DRAW_AP"); var guideDeck = new DeckState(); var guideEnemy = new DeckState(); var guideBattle = new BattleState(guideDeck, guideEnemy, 13) { PlayerActionPoints = 1 }; guideDeck.Setup([], "player"); guideEnemy.Setup([], "ai"); var guide = new CardInstance(guideDefinition); guideDeck.Hand.Add(guide); guideDeck.Hand.Add(new CardInstance(sampleDefinition)); guideDeck.Hand.Add(new CardInstance(sampleDefinition)); guideDeck.DrawPile.Add(new CardInstance(sampleDefinition)); guideDeck.DrawPile.Add(new CardInstance(sampleDefinition)); new CardApi(new CardExecutionContext { State = guideBattle, Card = guide, OwnerDeck = guideDeck, OpponentDeck = guideEnemy, Log = _ => { } }).ResolveCardEffect("DISCARD_DRAW_AP"); Check(guideDeck.DiscardPile.Count == 2 && guideDeck.Hand.Count == 3 && guideBattle.PlayerActionPoints == 3, "迷蒙指引在不足3张其他手牌时必须全部弃置并继续结算");
        var exhaustive = arena.content.cards.First(c => c.handler_key == "CONSUME_AP_REFUND_NEXT"); var apBattle = new BattleState(new DeckState(), new DeckState(), 14) { PlayerActionPoints = 3 }; new CardApi(new CardExecutionContext { State = apBattle, Card = new CardInstance(exhaustive), OwnerDeck = apBattle.PlayerDeck, OpponentDeck = apBattle.EnemyDeck, Log = _ => { } }).ResolveCardEffect("CONSUME_AP_REFUND_NEXT"); Check(apBattle.PlayerActionPoints == 0 && apBattle.PlayerNextTurnActionPointsOverride == 4, "机关算尽必须把下回合初始AP设置为当前剩余AP+1");
        var dummy = arena.GetNode<CheckButton>("%DummyMode"); dummy.ButtonPressed = true; arena.ResetTraining(); await Frame();
        for (var i = 0; i < 3; i++)
        {
            var dummySlot = arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(i);
            CheckSlotPortrait(dummySlot, $"res://assets/art/monsters/training_{i + 1}_battle.png", flipped: true);
        }
        Check(arena.RequiresHeroDeployment(), "有英雄牌和空位时必须部署英雄"); arena.GetNode<Button>("%EndTurnButton").EmitSignal(Button.SignalName.Pressed); await Frame(); Check(arena.GetNode<Label>("%Status").Text.Contains("必须先部署"), "未部署英雄时结束回合没有被阻止");
        arena.GetNode<Button>("%HeroBag").EmitSignal(Button.SignalName.Pressed); await Frame(); var heroButton = arena.GetNode<Container>("%HeroList").GetChildren().OfType<Button>().First(); heroButton.EmitSignal(Button.SignalName.Pressed);
        var ally = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0); var ally2 = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(1); var enemy = arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0); ally.Activate(); await Delay(.5); Check(ally.Unit?.Alive == true, "英雄部署失败"); Check(arena.GetNode<Label>("%Status").Text.Contains("已部署") && arena.GetNode<RichTextLabel>("%DetailText").Text.Contains($"{ally.Unit!.Hp} / {ally.Unit.MaxHp}"), "部署后提示或详情生命值未同步"); Check((int)GetPrivate(arena, "_ap")! == BattleState.DefaultActionPoints, "英雄部署不应消耗行动点"); arena.GetNode<Button>("%HeroBag").EmitSignal(Button.SignalName.Pressed); await Frame(); var secondHeroButton = arena.GetNode<Container>("%HeroList").GetChildren().OfType<Button>().First(); secondHeroButton.EmitSignal(Button.SignalName.Pressed); ally2.Activate(); await Frame(); Check(ally2.Unit == null, "每回合只能部署一名英雄");
        var info = arena.GetNode<Button>("%BattleInfo");
        var tools = info.GetParent<Control>();
        var hand = arena.GetNode<HandFan>("%Hand");
        info.ButtonPressed = true;
        ally.Activate(); enemy.Activate(); await Frame();
        var hp = enemy.Unit!.Hp;
        Check(enemy.DisplayText.Contains("预计"), "第一次点目标未写入攻击预览");
        enemy.Activate();
        await Delay(.22);
        Check(!ally.GetNode<Control>("Caption").Visible && !enemy.GetNode<Control>("Caption").Visible &&
            !ally.GetNode<Button>("%ContextSkillButton").Visible && tools.Modulate.A < .3f &&
            hand.MouseBehaviorRecursive == Control.MouseBehaviorRecursiveEnum.Disabled, "攻击演出未让出人物分镜");
        await Delay(1.28);
        Check(enemy.Unit.Hp < hp, "第二次点目标未结算攻击");
        Check(info.ButtonPressed && ally.GetNode<Control>("Caption").Visible && enemy.GetNode<Control>("Caption").Visible &&
            tools.Modulate.A > .98f && hand.MouseBehaviorRecursive == Control.MouseBehaviorRecursiveEnum.Inherited,
            "攻击演出结束后未恢复手牌和常驻战况");
        info.ButtonPressed = false;
        var hpAfterFirstAttack = enemy.Unit.Hp; ally.Activate(); enemy.Activate(); enemy.Activate(); await Frame();
        Check(enemy.Unit.Hp == hpAfterFirstAttack, "同一英雄每回合只能攻击一次");
        var deck = (DeckState)GetPrivate(arena, "_deck")!; var stealDef = arena.content.cards.First(c => c.handler_key == "STEAL_TEMPORARY"); var counterDef = arena.content.cards.First(c => c.handler_key == "CANCEL_DRAW");
        var playerCounter = new CardInstance(counterDef); deck.Hand.Add(playerCounter); arena.RefreshAll(); await Frame(); var passiveTile = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().First(t => t.Card == playerCounter); passiveTile.EmitSignal(Button.SignalName.Pressed); await Frame(); var gate = arena.GetNode<PassiveGate>("%PassiveGate"); Check(gate.PlayerCardCount == 0 && deck.Hand.Contains(playerCounter), "被动锦囊第一次左键不应直接打出"); passiveTile.EmitSignal(Button.SignalName.Pressed); await Frame(); Check(gate.PlayerCardCount == 1 && gate.EnemyCardCount == 0 && !deck.Hand.Contains(playerCounter), "被动锦囊第二次左键未设置到独立战门");
        var liveBattle = (BattleState)GetPrivate(arena, "_battle")!;
        var enemyCounter = new CardInstance(arena.content.cards.First(c => c.card_kind == CardDefinition.CardKind.Passive && c != counterDef), "ai");
        Check(liveBattle.SetPassive("ai", liveBattle.NextPassiveGateIndex("ai"), enemyCounter), "测试敌方伏牌登记失败");
        arena.RefreshAll();
        await Frame();
        Check(gate.CardCount == 2 && gate.PlayerCardCount == 1 && gate.EnemyCardCount == 1, "战门没有同时统计敌我双方伏牌");
        var sidebar = arena.GetNode<BattleRightSidebar>("%ContentHost");
        foreach (var click in new[] { MouseButton.Left, MouseButton.Right })
        {
            sidebar.ShowCommanderOverview();
            gate.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
            await Frame();
            Check(gate.Expanded, "单击战门没有横向展开敌我双方伏牌");
            var ownFace = gate.ExpandedPlayerCard;
            var face = ownFace?.GetChildren().OfType<CardVisual>().SingleOrDefault();
            Check(ownFace != null && ownFace.Card == playerCounter && !ownFace.FaceDown &&
                face?.GetNode<Label>("CardName").Text == playerCounter.Definition.display_name &&
                face.GetNode<TextureRect>("Illustration").Texture != null, "展开战门没有显示我方伏牌卡面");
            Check(!gate.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Visible && label.Text == enemyCounter.Definition.display_name),
                "展开战门泄露了敌方伏牌名称");
            if (click == MouseButton.Left) ownFace!.EmitSignal(Button.SignalName.Pressed);
            else ownFace!.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = click, Pressed = true });
            await Frame();
            Check(!gate.Expanded && sidebar.Mode == BattleRightSidebar.RightPanelMode.CardDetail, $"{click} 未显示我方伏牌简介");
        }
        SetPrivate(arena, "_ap", 3); var steal = new CardInstance(stealDef); deck.Hand.Add(steal); arena.RefreshAll(); await Frame(); var tile = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().First(t => t.Card == steal); tile.EmitSignal(Button.SignalName.Pressed); await Frame(); tile.EmitSignal(Button.SignalName.Pressed); await Delay(2.0); Check(deck.DiscardPile.Contains(steal), "拿来主义未进入弃牌堆");
        var savedAlly = ally.Unit!;
        var originalType = savedAlly.Type;
        savedAlly.Cooldown = 3;
        savedAlly.OriginalType = originalType;
        savedAlly.Type = "无职业";
        savedAlly.RuntimeInts[BattleState.RestoreStatsOnRound] = liveBattle.Turn + 1;
        var suspended = arena.CaptureSave();
        var rabbit = ownershipBattle.PendingSummons.Single().Unit;
        suspended.EnemySlots[3] = new UnitSave
        {
            DefinitionId = rabbit.Id, Name = rabbit.Name, Type = rabbit.Type, Hp = rabbit.Hp, MaxHp = rabbit.MaxHp,
            RuntimeInts = new(rabbit.RuntimeInts)
        };
        var manager = GameSaveManager.Instance;
        manager.PendingSave = JsonSerializer.Deserialize<BattleSave>(JsonSerializer.Serialize(suspended));
        manager.ResumePendingSave = true;
        arena.QueueFree(); await Frame();

        var restored = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        AddChild(restored); await Frame();
        var restoredBattle = (BattleState)GetPrivate(restored, "_battle")!;
        var restoredAlly = restored.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0).Unit;
        var restoredRabbit = restored.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(3).Unit;
        var bystander = restored.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(1).Unit!;
        var beforeExplosion = bystander.Hp;
        Check(restored.GetNode<CheckButton>("%DummyMode").ButtonPressed && restoredAlly is { Cooldown: 3, Type: "无职业" },
            "续战应恢复训练设置、单位冷却和临时状态");
        Check(beforeExplosion > 0 && restoredRabbit is { Alive: true, CanAttack: false, CanRetaliate: false, CardTargetable: false, CountsForOutcome: false },
            "续战应恢复活兔子和召唤物限制");
        CheckSlotPortrait(restored.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(3),
            "res://assets/art/monsters/rabbit_battle.png", flipped: true);
        Check(restoredBattle.PlayerDeck.Hand.All(card => card.Zone == CardInstance.ZoneKind.Hand) &&
            restoredBattle.Passives.All(passive => passive.Card.Zone == CardInstance.ZoneKind.Set),
            "续战应恢复卡牌的手牌和战门区域");
        restoredBattle.AdvanceTurn();
        Check(restoredAlly!.Type == originalType && restoredAlly.OriginalType == null, "读档后临时职业应按原定时间恢复");
        restoredBattle.AdvanceTurn();
        Check(restoredRabbit!.Alive && bystander.Hp == beforeExplosion, "兔子应等待三个完整轮次");
        restoredBattle.AdvanceTurn();
        Check(!restoredRabbit.Alive && bystander.Hp == Math.Max(0, beforeExplosion - 25), "读档后兔子应按原定时间自爆");
        CheckGuardArmor(restored, restoredBattle);
        restored.QueueFree(); await Frame();

        StoryRun.RestoreBattle(2, 3);
        var battleScene = GD.Load<PackedScene>("res://scenes/training_arena.tscn");
        var story = battleScene.Instantiate<TrainingArena>();
        AddChild(story); await Frame();
        var storyBoss = story.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0).Unit!;
        storyBoss.Hp -= 7;
        var bossId = storyBoss.Id;
        var bossHp = storyBoss.Hp;
        var storyCheckpoint = story.CaptureSave();
        Check(storyCheckpoint is { CampaignSlot: 2, StageId: 3 } && storyCheckpoint.EnemyHeroBagIds.Count == 0,
            "故事对局应保存档案、关卡和固定敌方阵容");
        story.QueueFree(); await Frame();
        StoryRun.StartTraining();
        manager.PendingSave = JsonSerializer.Deserialize<BattleSave>(JsonSerializer.Serialize(storyCheckpoint));
        manager.ResumePendingSave = true;
        var storyRestored = battleScene.Instantiate<TrainingArena>();
        AddChild(storyRestored); await Frame();
        var restoredBoss = storyRestored.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0).Unit;
        Check(StoryRun.ActiveSlot == 2 && StoryRun.CurrentStage?.Id == 3 && restoredBoss is not null &&
            restoredBoss.Id == bossId && restoredBoss.Hp == bossHp &&
            storyRestored.GetNode<Label>("%Title").Text.Contains("迷雾主宰"),
            "故事对局读档必须恢复关卡、Boss 资源和实时生命值");
        storyRestored.QueueFree(); await Frame();
        StoryRun.StartTraining();
    }
    private void CheckBattlePortraits(TrainingContent content)
    {
        var row = new Control { Size = new Vector2(1920, 438), Visible = false };
        AddChild(row);
        var slot = GD.Load<PackedScene>("res://scenes/components/unit_slot.tscn").Instantiate<UnitSlot>();
        row.AddChild(slot);
        slot.Size = new Vector2(384, row.Size.Y);
        foreach (var hero in content.heroes)
        {
            var path = $"res://assets/art/heroes/{hero.id}/{hero.id}_portrait_keyed.png";
            Check(hero.artwork is { } art && art.ResourcePath == path && art == hero.battle_portrait &&
                art.GetWidth() >= 512 && art.GetHeight() >= 1024, $"{hero.id} 的出战和图鉴立绘不一致或尺寸异常");
            var unit = new UnitState { Definition = hero, Hp = 1, MaxHp = 1 };
            slot.Position = Vector2.Zero;
            slot.SetUnit(unit);
            CheckSlotPortrait(slot, path, flipped: true, hero);
            slot.Position = Vector2.Right * (row.Size.X - slot.Size.X);
            slot.Refresh();
            CheckSlotPortrait(slot, path, flipped: false, hero);
            unit.Hp = 0;
            slot.Refresh();
            CheckSlotPortrait(slot, path, flipped: false, hero);
        }
        // 旧像素资源仍可在没有高清立绘时按存活状态切换。
        var legacy = new HeroDefinition { idle_artwork = content.monsters[0].artwork, defeated_artwork = content.monsters[1].artwork };
        var previous = new UnitState { Definition = legacy, Hp = 1, MaxHp = 1 };
        slot.SetUnit(previous);
        CheckSlotPortrait(slot, legacy.idle_artwork!.ResourcePath, flipped: false);
        previous.Hp = 0;
        slot.Refresh();
        CheckSlotPortrait(slot, legacy.defeated_artwork!.ResourcePath, flipped: false);
        slot.SetUnit(null);
        Check(slot.GetNode<TextureRect>("%CharacterSprite") is { Visible: false, Texture: null }, "清空阵位后仍残留旧立绘");
        row.QueueFree();

        foreach (var path in StoryRun.Stages.SelectMany(stage => stage.Enemies).Distinct())
        {
            var enemy = MonsterDefinition.ForPath(path);
            Check(ReferenceEquals(enemy, MonsterDefinition.ForPath(path)), "关卡怪物定义应在预览、备战和战场间复用");
            CheckPortrait(enemy.artwork, $"res://assets/art/monsters/{enemy.id}_battle.png");
        }
    }

    private static void CheckGuardArmor(TrainingArena arena, BattleState battle)
    {
        var iron = arena.content.heroes.Single(h => h.id.ToString() == "hero_role_1");
        var guard = new HeroCardInstance(iron).Deploy();
        guard.MaxHp = 100;
        foreach (var (hp, early, at13, at16, at21, at22) in new[]
        {
            (81, 0, 0, 0, 0, 0), (80, 20, 20, 20, 20, 20),
            (60, 35, 35, 35, 35, 35), (40, 50, 49, 46, 41, 40)
        })
        {
            guard.Hp = hp;
            foreach (var (round, expected) in new[] { (1, early), (12, early), (13, at13), (16, at16), (21, at21), (22, at22), (99, at22) })
                Check(DamageResolution.ModifyNormalDamage(guard, 100, round) == 100 - expected,
                    $"荆铁 {hp}% 生命第 {round} 轮减伤应为 {expected}%");
        }

        // 从旧档直接恢复到后期，双方都没有单独保存护甲计数。
        var save = arena.CaptureSave();
        save.Turn = 21;
        UnitSave IronSave() => new() { DefinitionId = iron.id.ToString(), Name = iron.display_name, Type = iron.TypeName(), Hp = 40, MaxHp = 100 };
        save.PlayerSlots[0] = IronSave();
        save.EnemySlots[0] = IronSave();
        save.EnemySlots[0]!.RuntimeFlags.Add("arena_training_armor");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(TrainingArena).GetMethod("RestoreSave", flags)!.Invoke(arena, [save]);
        var own = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0).Unit!;
        var enemy = arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0).Unit!;
        Check(battle.Turn == 21 && BattleReadout.Unit(own, false, round: battle.Turn).Contains("护甲减伤 41%")
            && BattleReadout.Unit(enemy, true, round: battle.Turn).Contains("护甲减伤 41%"), "读档后应显示双方当轮减伤");
        Check(DamageResolution.ModifyNormalDamage(own, 100, 21) == 59 && DamageResolution.ModifyNormalDamage(enemy, 100, 21) == 59
            && DamageResolution.ModifyNormalDamage(enemy, 100, 13) == 58,
            "竞技护甲只取较低上限，不应二次乘算");
        battle.AdvanceTurn();
        var newcomer = new HeroCardInstance(iron, "ai").Deploy();
        newcomer.Hp = 40;
        Check(DamageResolution.ModifyNormalDamage(enemy, 100, battle.Turn) == 60
            && DamageResolution.ModifyNormalDamage(newcomer, 100, battle.Turn) == 60, "第22轮竞技护甲和新部署荆铁均应减伤40%");
        own.ShieldPoints = 5;
        own.DamageTakenMultiplier = 1.2f;
        var preview = typeof(TrainingArena).GetMethod("DamageChange", flags)!.Invoke(arena, [own, 25, "NORMAL"]);
        Check((string?)preview == "生命 40 → 28" && own.Hp == 40 && own.ShieldPoints == 5, "预览应按实际轮次计算，不消耗护盾");
        var hit = new CardInstance(arena.content.cards.First(c => c.handler_key == "DEAL_DAMAGE"), "ai");
        var api = new CardApi(new CardExecutionContext { State = battle, OwnerDeck = battle.EnemyDeck, OpponentDeck = battle.PlayerDeck,
            Card = hit, Target = own, Log = _ => { } });
        Check(api.DamageTarget(25) == 12 && own.Hp == 28 && own.ShieldPoints == 0, "普通伤害应先减伤再扣盾，最后结算易伤");
        own.ShieldPoints = 20;
        Check(api.DealDamage(own, 10, "TRUE") == 10 && own.ShieldPoints == 20, "真伤应绕过荆铁护甲、护盾和普通易伤");
    }

    private static void CheckSlotPortrait(UnitSlot slot, string path, bool flipped, HeroDefinition? hero = null)
    {
        var sprite = slot.GetNode<TextureRect>("%CharacterSprite");
        if (hero != null)
        {
            var expected = hero.battle_portrait!.GetSize();
            var eye = sprite.Position + sprite.Size * new Vector2(flipped ? 1 - hero.portrait_center_x : hero.portrait_center_x, hero.portrait_eye_y);
            Check(sprite.Texture?.ResourcePath == path && sprite.Texture.GetSize() == expected
                && Mathf.Abs(sprite.Size.X - sprite.Size.Y * expected.Aspect()) <= 1.5f
                && sprite.Size.Y > slot.Size.Y && sprite.Size.Y < slot.Size.Y * 4f
                && eye.X > slot.Size.X * .15f && eye.X < slot.Size.X * .85f
                && eye.Y > slot.Size.Y * .08f && eye.Y < slot.Size.Y * .58f, $"战场立绘或眼位取景错误：{path}，眼位 {eye}");
        }
        else CheckPortrait(sprite.Texture, path);
        Check(sprite.Visible && sprite.FlipH == flipped && sprite.TextureFilter == CanvasItem.TextureFilterEnum.Nearest &&
            !slot.GetNode<Label>("%CharacterPlaceholder").Visible, $"立绘朝向、过滤或可见性错误：{path}");
    }

    private static void CheckPortrait(Texture2D? texture, string path)
    {
        Check(texture?.ResourcePath == path && texture.GetSize() == new Vector2(128, 160), $"战斗立绘路径或尺寸错误：{path}");
    }

    private static object? GetPrivate(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);
    private static void SetPrivate(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Delay(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
}
