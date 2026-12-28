using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class BattleUiSmoke : Node
{
    public override async void _Ready()
    {
        try { await Run(); GD.Print("CSHARP_BATTLE_UI_SMOKE_OK"); GetTree().Quit(0); }
        catch (Exception exception) { GD.PushError("BATTLE_UI_SMOKE_FAILED: " + exception); GetTree().Quit(1); }
    }

    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Delay(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private static void PressKey(SubViewport viewport, Key key)
    {
        viewport.PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
        viewport.PushInput(new InputEventKey { Keycode = key, Pressed = false }, true);
    }

    private static void MovePointer(SubViewport viewport, Vector2 point) =>
        viewport.PushInput(new InputEventMouseMotion
        {
            Position = point, GlobalPosition = point, Relative = point - viewport.GetMousePosition()
        }, true);

    private static void Click(SubViewport viewport, Control control)
    {
        var point = control.GetGlobalRect().GetCenter();
        MovePointer(viewport, point);
        foreach (var pressed in new[] { true, false })
            viewport.PushInput(new InputEventMouseButton
            {
                Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                ButtonMask = pressed ? MouseButtonMask.Left : 0, Pressed = pressed
            }, true);
    }

    private async Task Run()
    {
        var viewport = new SubViewport { Size = new Vector2I(1920, 1080), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, GuiEmbedSubwindows = true };
        AddChild(viewport);
        var arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        viewport.AddChild(arena);
        viewport.NotifyMouseEntered();
        await Frame(); await Frame();

        var root = arena.GetNode<Control>("Margin/Root");
        var top = arena.GetNode<Control>("Margin/Root/TopBar");
        var left = arena.GetNode<Control>("Margin/Root/MainRow/LeftSidebar");
        var center = arena.GetNode<Control>("Margin/Root/MainRow/CenterColumn");
        var right = arena.GetNode<Control>("Margin/Root/MainRow/RightSidebar");
        var battlefield = arena.GetNode<Control>("Margin/Root/MainRow/CenterColumn/Battlefield");
        var handArea = arena.GetNode<Control>("Margin/Root/MainRow/CenterColumn/HandArea");
        var hand = arena.GetNode<HandFan>("%Hand");
        var roster = arena.GetNode<Container>("%HeroList");
        var heroBagButton = arena.GetNode<Button>("%HeroBag");
        var gate = arena.GetNode<PassiveGate>("%PassiveGate");
        var resourceDock = arena.GetNode<GridContainer>("Margin/Root/MainRow/LeftSidebar/LeftMargin/LeftContent/Piles");
        Check(Mathf.IsEqualApprox(root.Size.X, viewport.Size.X) && center.GetGlobalRect().IsEqualApprox(root.GetGlobalRect()),
            "战场应铺满视口，不能被两侧按钮挤成固定中栏");
        Check(top.GetGlobalRect().End.Y <= gate.GlobalPosition.Y && left.MouseFilter == Control.MouseFilterEnum.Ignore
            && right.MouseFilter == Control.MouseFilterEnum.Ignore, "浮动区空白处不能拦截战场输入");
        Check(Mathf.IsEqualApprox(battlefield.Size.X, center.Size.X) && Mathf.IsEqualApprox(handArea.Size.X, center.Size.X * .75f)
            && handArea.GetGlobalRect().End.Y == center.GetGlobalRect().End.Y && hand.Size.Y >= CardTile.NativeSize.Y,
            "横贯战场的分镜与下沿悬浮的手牌布局错误");
        Check(handArea.GetThemeStylebox("panel") is StyleBoxEmpty && battlefield.GetThemeStylebox("panel") is StyleBoxEmpty
            && !hand.ClipContents && !hand.GetParent<Control>().ClipContents, "战场和手牌应无底板，进场浮起的卡牌不能被裁切");
        Check(!arena.GetNode<Label>("Margin/Root/MainRow/CenterColumn/HandArea/HandSection/HandHeader").Visible, "重复的手牌标题仍在占用卡面高度");
        Check(left is MarginContainer && left.IsAncestorOf(roster) && !roster.IsVisibleInTree() && heroBagButton.IsVisibleInTree(),
            "待命名单默认应收起，保留可见的待命入口");
        MovePointer(viewport, heroBagButton.GetGlobalRect().GetCenter());
        await Delay(.26);
        Check(roster.IsVisibleInTree()
            && roster.GetChildren().OfType<HeroReserveButton>().Count(button => !button.Disabled) == TrainingContent.TeamSize,
            "移入待命入口后未展开全部可部署英雄");
        Check(gate.GetGlobalRect().End.Y <= heroBagButton.GlobalPosition.Y && heroBagButton.GetGlobalRect().End.Y <= roster.GlobalPosition.Y
            && roster.GetParent<ScrollContainer>().GetGlobalRect().End.Y <= resourceDock.GlobalPosition.Y,
            "左侧战门、待命英雄与牌堆应从上至下排列且互不覆盖");
        MovePointer(viewport, roster.GetChildren().OfType<HeroReserveButton>().First().GetGlobalRect().GetCenter());
        await Delay(.26);
        Check(roster.IsVisibleInTree(), "指针从入口移到英雄头像时不应误收起名单");
        MovePointer(viewport, battlefield.GetGlobalRect().GetCenter());
        await Delay(.4);
        Check(!roster.IsVisibleInTree(), "指针离开待命区域后名单没有收起");
        Click(viewport, heroBagButton); await Delay(.26);
        Check(roster.IsVisibleInTree(), "点按待命入口后未展开英雄名单");
        PressKey(viewport, Key.Escape); await Delay(.26);
        Check(!roster.IsVisibleInTree() && arena.RequiresHeroDeployment(), "Esc 应收起待命名单并保留本回合部署机会");
        MovePointer(viewport, battlefield.GetGlobalRect().GetCenter());
        Click(viewport, gate); await Delay(.3);
        Check(gate.Expanded, "点击伏牌封面没有打开书页");
        var popup = gate.GetChildren().OfType<PopupPanel>().Single();
        popup.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        popup.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
        await Frame(); await Frame();
        Check(!gate.Expanded, "按 Esc 没有关闭伏牌书");
        Check(resourceDock.Columns == 1 && resourceDock.GetChildren().OfType<Button>().SequenceEqual(
            new[] { arena.GetNode<Button>("%DrawPile"), arena.GetNode<Button>("%DiscardPile"), arena.GetNode<Button>("%CatalogButton") }),
            "抽牌堆、弃牌堆与锦囊总览未在待命区下方按单列排列");
        Check(arena.FindChild("CancelButton", true, false) == null, "CancelButton 仍作为常驻UI存在");
        Check(arena.FindChild("SkillButton", true, false) == null, "SkillButton 仍作为常驻UI存在");
        Check(arena.FindChildren("ActionPoints", "Label", true, false).Count == 1, "AP仍存在多个常驻Label");
        var enemyHand = arena.GetNode<HBoxContainer>("%EnemyHand");
        Check(right.IsAncestorOf(enemyHand) && enemyHand.IsVisibleInTree()
            && enemyHand.GetGlobalRect().End.Y <= arena.GetNode<TurnControl>("%TurnControl").GlobalPosition.Y
            && enemyHand.GetChildren().OfType<CardTile>().All(card => card.FaceDown), "敌方手牌应在右侧回合按钮上方，仅展示牌背");

        var allyRow = arena.GetNode<HBoxContainer>("%AllyRow");
        var enemyRow = arena.GetNode<HBoxContainer>("%EnemyRow");
        var allies = allyRow.GetChildren().OfType<UnitSlot>().ToArray();
        var enemies = enemyRow.GetChildren().OfType<UnitSlot>().ToArray();
        Check(allies.Length == 5 && enemies.Length == 5, "BattleSlot 未保持5v5复用");
        for (var index = 0; index < 5; index++)
            Check(allies[index].SlotIndex == index && enemies[index].SlotIndex == index, $"第{index + 1}个逻辑站位编号错误");
        Check(allies.Concat(enemies).All(slot => slot.IsVisibleInTree() == (slot.Unit?.Alive == true)), "未部署时空位不应占用分镜");
        Check(enemyRow.GetGlobalRect().End.Y == allyRow.GlobalPosition.Y && Mathf.Abs(enemyRow.Size.Y - allyRow.Size.Y) <= 1
            && allyRow.Size.Y > battlefield.Size.Y * .45f, "敌我分镜应在中线两侧平分战场");
        var initialWidth = center.Size.X;
        viewport.Size = new Vector2I(2160, 1080); await Frame(); await Frame();
        Check(center.Size.X > initialWidth && Mathf.IsEqualApprox(center.Size.X, allyRow.Size.X)
            && Mathf.IsEqualApprox(center.Size.X, enemyRow.GetParent<Control>().Size.X) && Mathf.IsEqualApprox(center.Size.X*.75f, hand.Size.X),
            "加宽视口时分镜和手牌未随视口一起扩展");
        viewport.Size = new Vector2I(1920, 1080); await Frame(); await Frame();
        Check(arena.RequiresHeroDeployment(), "首回合有英雄牌且有空位时未强制部署");
        arena.GetNode<Button>("%EndTurnButton").EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(arena.GetNode<Label>("%Title").Text.Contains("第 1 回合") && arena.GetNode<Label>("%Status").Text.Contains("必须先部署"), "未部署英雄仍可结束回合");
        var cue = arena.GetNode<Label>("%Status");
        Check(cue.Size.X < viewport.Size.X * .5f && !cue.GetGlobalRect().Intersects(arena.GetNode<Button>("%BattleInfo").GetGlobalRect()),
            "短提示底色应贴合文字且避开战况按钮");
        var heroBag = (List<HeroCardInstance>)GetPrivate(arena, "_heroBag")!;
        heroBag.Clear(); Check(!arena.RequiresHeroDeployment(), "英雄牌为空时没有豁免强制部署");
        arena.ResetTraining(); await Frame();
        for (var index = 0; index < allies.Length; index++) allies[index].SetUnit(new HeroCardInstance(arena.content.heroes[index % arena.content.heroes.Count]).Deploy());
        Check(!arena.RequiresHeroDeployment(), "我方场地占满时没有豁免强制部署");
        arena.ResetTraining(); await Frame();

        var rightPanel = arena.GetNode<BattleRightSidebar>("%ContentHost");
        var detailText = arena.GetNode<RichTextLabel>("%DetailText");
        var rightClick = new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true };
        var firstCard = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().First();
        firstCard.EmitSignal(Control.SignalName.GuiInput, rightClick); await Frame();
        Check(rightPanel.Mode == BattleRightSidebar.RightPanelMode.CommanderOverview, "右键仍会打开卡牌详情");
        firstCard.EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(rightPanel.Mode == BattleRightSidebar.RightPanelMode.CardDetail, "左键选中卡牌未同步左下角详情");
        var detail = arena.GetNode<Control>("%DetailView");
        Check(!resourceDock.Visible && detail.IsVisibleInTree() &&
            !detail.GetGlobalRect().Intersects(enemyRow.GetGlobalRect()) &&
            detail.GetGlobalRect().End.X < firstCard.GlobalPosition.X,
            "选牌详情应暂代牌堆，不能挡住敌方末格或手牌");
        var toggleRules = detail.FindChildren("ToggleCardRules", "Button", true, false).OfType<Button>().Single();
        string summary = detailText.Text;
        Check(toggleRules.IsVisibleInTree() && toggleRules.Text == "完整规则", "预览应先显示简明要点");
        toggleRules.EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(toggleRules.Text == "返回要点" && detailText.Text != summary, "未切换至完整规则");
        toggleRules.EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(detailText.Text == summary, "返回要点时卡牌正文或费用丢失");
        PressKey(viewport, Key.Escape); await Frame();
        Check(resourceDock.Visible && !detail.Visible && rightPanel.Mode == BattleRightSidebar.RightPanelMode.CommanderOverview, "取消选择未恢复指挥官总览");

        enemies[0].SetUnit(new HeroCardInstance(arena.content.heroes[1], "ai").Deploy());
        enemies[0].GetNode<Button>("%InteractionArea").EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(rightPanel.Mode == BattleRightSidebar.RightPanelMode.EnemyDetail, "左键选中敌人未同步左下角详情");
        var enemyDefinition = arena.content.heroes[1];
        Check(!detailText.Text.Contains(enemyDefinition.skill_1_text) && !detailText.Text.Contains(enemyDefinition.passive_text) && !detailText.Text.Contains(enemyDefinition.leader_bonus_text), "EnemyDetail 泄露了敌方完整技能、被动或队长能力");
        allies[0].SetUnit(new HeroCardInstance(arena.content.heroes[0]).Deploy());
        allies[0].GetNode<Button>("%InteractionArea").EmitSignal(Button.SignalName.Pressed); await Frame();
        Check(rightPanel.Mode == BattleRightSidebar.RightPanelMode.HeroDetail, "左键选中我方英雄未同步左下角详情");
        Check(detailText.Text.Contains(arena.content.heroes[0].skill_1_text), "HeroDetail 没有显示我方已知技能");
        allies[0].Activate(); await Frame();
        var contextSkill = allies[0].GetNode<Button>("%ContextSkillButton");
        Check(contextSkill.Visible, "选择我方英雄后技能上下文动作没有出现");
        contextSkill.EmitSignal(Button.SignalName.Pressed); await Frame();
        var skills = arena.GetNode<AcceptDialog>("%SkillDialog");
        Check(skills.Visible && skills.Title.Contains(allies[0].Unit!.Name)
            && arena.GetNode<VBoxContainer>("%SkillList").GetChildren().OfType<Button>().Any(option =>
                option.Text.Contains(arena.content.heroes[0].FirstSkillAt(allies[0].Unit!.Star))), "技能选项缺少英雄或当前星级描述");
        skills.Hide(); await Frame();
        Check(!arena.GetChildren().OfType<CanvasLayer>().Any(layer => layer.Name == "DialogShade"), "关闭技能窗口后遮罩未收回");
        battlefield.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { Position = battlefield.GlobalPosition + battlefield.Size / 2f, ButtonIndex = MouseButton.Left, Pressed = true }); await Frame();
        Check(!contextSkill.Visible && rightPanel.Mode == BattleRightSidebar.RightPanelMode.CommanderOverview, "左键空白没有取消英雄选择、预览或详情");
        Check(!allies[0].DisplayText.Contains("等待部署") && !enemies[1].DisplayText.Contains("等待敌方部署"), "空战位仍显示重复等待说明");
        await CheckBattleInfo(viewport, arena, allies, enemies);

        var turnControl = arena.GetNode<TurnControl>("%TurnControl");
        Check(turnControl.Current == BattleState.DefaultActionPoints && turnControl.Maximum == BattleState.DefaultActionPoints && !turnControl.Suggested, "TurnControl没有显示默认5点AP或错误进入提示态");
        Check(turnControl.Size == new Vector2(288, 150) && turnControl.LitSegments == TurnControl.SegmentCount,
            "回合控件应为 288×150，满 AP 时亮起全部进度格");
        var apLabel = arena.GetNode<Label>("%ActionPoints");
        var endTurnButton = arena.GetNode<Button>("%EndTurnButton");
        Check(apLabel.IsVisibleInTree() && endTurnButton.IsVisibleInTree()
            && apLabel.GetGlobalRect().End.Y <= endTurnButton.GlobalPosition.Y
            && endTurnButton.GetGlobalRect().End.Y <= turnControl.GetGlobalRect().End.Y,
            "回合控件需在上方显示 AP，下方保留独立的结束回合按钮");
        turnControl.SetActionPoints(3, 5, false); Check(turnControl.LitSegments == 10 && arena.GetNode<Label>("%ActionPoints").Text == "AP 3/5", "3/5应显示10格及动态文本");
        turnControl.SetActionPoints(5, 7, false); Check(turnControl.LitSegments == 11 && arena.GetNode<Label>("%ActionPoints").Text == "AP 5/7", "5/7应显示11格及动态上限");
        turnControl.SetActionPoints(0, 5, true); await Frame();
        var suggestedOverlay = arena.GetNode<Control>("%SuggestedOverlay");
        Check(turnControl.LitSegments == 0 && turnControl.Suggested && turnControl.Current == 0 && turnControl.Maximum == 5, "Suggested不应篡改AP且0/5应为0格");
        Check(suggestedOverlay.Visible, "0 AP Suggested应通过独立低频提示层表达，不能强行点亮AP格");
        turnControl.SetDisabled(true); await Frame();
        Check(arena.GetNode<Button>("%EndTurnButton").Disabled && !suggestedOverlay.Visible && turnControl.Modulate.A < 1f, "Disabled应优先于Suggested，并禁用按钮、隐藏提示态及降低整体亮度");
        turnControl.SetDisabled(false);
        turnControl.SetActionPoints(BattleState.DefaultActionPoints, BattleState.DefaultActionPoints, false);
        SetPrivate(arena, "_ap", 0); arena.RefreshAll(); await Frame();
        Check(turnControl.Current == 0 && !turnControl.Suggested && contextSkill.Visible && !contextSkill.Disabled,
            "AP归零但仍有免费技能时，应显示技能入口并暂停结束回合提示");
        SetPrivate(arena, "_ap", BattleState.DefaultActionPoints); arena.RefreshAll(); await Frame();

        var allyCard = new CardInstance(arena.content.cards.First(card => card.target_kind == CardDefinition.TargetKind.AllyHero));
        var dragTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>(); AddChild(dragTile); dragTile.Setup(allyCard); await Frame();
        var dropped = false; allies[0].CardDropped += (_, card) => dropped = card == allyCard;
        dragTile.ForceDrag(dragTile.GetInstanceId(), new Button { CustomMinimumSize = CardTile.NativeSize });
        var dragData = dragTile.GetViewport().GuiGetDragData();
        Check(allies[0]._CanDropData(Vector2.Zero, dragData), "合法锦囊拖拽目标未被识别");
        allies[0]._DropData(Vector2.Zero, dragData); await Frame();
        Check(dropped, "Drag/Drop 回调没有把卡牌交给合法战位");
        enemies[0].SetInteractionEnabled(false);
        var modeBeforeDisabledClick = rightPanel.Mode;
        enemies[0].GetNode<Button>("%InteractionArea").EmitSignal(Control.SignalName.GuiInput, rightClick); await Frame();
        Check(rightPanel.Mode == modeBeforeDisabledClick, "禁用战斗交互后敌方战位仍响应输入");
        Check(!enemies[0]._CanDropData(Vector2.Zero, dragData), "禁用战斗交互后敌方战位仍接收拖放");
        dragTile.GetViewport().GuiCancelDrag();
        dragTile.QueueFree();

        var fan = new HandFan { Size = new Vector2(1280, 268) }; AddChild(fan); await Frame();
        foreach (var count in new[] { 1, 2, 4, 5, 6, 8 })
        {
            foreach (var child in fan.GetChildren()) child.QueueFree();
            await Frame();
            for (var index = 0; index < count; index++) fan.AddChild(new Button());
            await Frame(); fan.ArrangeCards(); await Frame();
            var cards = fan.GetChildren().OfType<Control>().ToArray();
            Check(cards.Length == count, $"{count}张手牌布局数量错误");
            Check(cards.All(card => card.Size.IsEqualApprox(HandFan.NormalCardSize)), $"{count}张手牌未保持192×244正式显示尺寸");
            var expectedRatio = CardVisual.NativeSize.X / CardVisual.NativeSize.Y;
            Check(cards.All(card => Mathf.IsEqualApprox(card.Size.X / card.Size.Y, expectedRatio)), $"{count}张手牌未保持192:244");
            Check(cards.All(card => card.Position.X >= 0 && card.Position.X + card.Size.X <= fan.Size.X + .5f), $"{count}张手牌越出HandArea");
            if (count > 1) Check(cards.First().Rotation < cards.Last().Rotation, $"{count}张手牌没有形成扇形旋转");
        }
        var hoverCard = fan.GetChild<Control>(3); hoverCard.EmitSignal(Control.SignalName.MouseEntered); await Delay(.2);
        Check(Mathf.IsEqualApprox(hoverCard.Rotation, 0, .01f) && Mathf.IsEqualApprox(hoverCard.Scale.X, HandFan.HoverScale, .01f), "Hover未回正并放大到约202×256");
        hoverCard.EmitSignal(Control.SignalName.MouseExited); await Delay(.2);
        Check(Mathf.IsEqualApprox(hoverCard.Scale.X, 1, .01f), "Hover结束后卡牌未平滑回位");
        fan.SetDeploying(false);
        var crowded = fan.GetChildren().OfType<Control>().ToArray();
        var battlePositions = crowded.Select(card => card.GetTransform()).ToArray();
        hoverCard.EmitSignal(Control.SignalName.MouseEntered);
        fan.SetSelected(3);
        await Delay(.2);
        Check(crowded.Select(card => card.GetTransform()).SequenceEqual(battlePositions),
            "八张战斗手牌在悬停或选中时挪动了原有牌位");

        var battle = (BattleState)GetPrivate(arena, "_battle")!;
        battle.SetReserveHeroCount("player", 0);
        battle.SetReserveHeroCount("ai", 0);
        battle.PlayerUnits.Clear();
        battle.EnemyUnits.Clear();
        battle.EvaluateOutcome(); await Frame();
        Check(battle.IsFinished && arena.GetNode<Button>("%EndTurnButton").Disabled && !suggestedOverlay.Visible, "BattleEnded后TurnControl仍接受输入或保留Suggested提示态");

        fan.QueueFree(); viewport.QueueFree(); await Frame();
        // 在 Godot 原生库仍可用时释放场景测试中大量 GetChildren() 返回的数组。
        await Delay(.25);
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private async Task CheckBattleInfo(SubViewport viewport, TrainingArena arena, UnitSlot[] allies, UnitSlot[] enemies)
    {
        var toggle = arena.GetNode<Button>("%BattleInfo");
        var hand = arena.GetNode<HandFan>("%Hand");
        var deck = (DeckState)GetPrivate(arena, "_deck")!;
        var original = deck.Hand.ToArray();
        var targeted = new CardInstance(arena.content.cards.Single(c => c.handler_key == "STAR_UP"));
        var untargeted = new CardInstance(arena.content.cards.Single(c => c.handler_key == "STEAL_TEMPORARY"));
        deck.Hand.Add(targeted);
        deck.Hand.Add(untargeted);
        arena.RefreshAll(); await Frame(); await Frame();
        var deployed = allies.Concat(enemies).Where(slot => slot.Unit?.Alive == true).ToArray();
        Check(allies[0].Unit?.Alive == true && enemies[0].Unit?.Alive == true, "战况测试需要敌我双方均有在场英雄");
        bool Captions(bool visible) => deployed.All(slot => slot.GetNode<Control>("Caption").IsVisibleInTree() == visible);
        async Task Select(CardInstance card)
        {
            var tile = hand.GetChildren().OfType<CardTile>().Single(tile => tile.Card == card);
            tile.EmitSignal(Button.SignalName.Pressed);
            await Frame();
            Check(ReferenceEquals(GetPrivate(arena, "_pendingCard"), card), $"未选中测试锦囊「{card.Definition.display_name}」");
        }

        Check(toggle.IsVisibleInTree() && toggle.ToggleMode && !toggle.ButtonPressed && Captions(false),
            "战况开关应默认关闭，隐藏所有在场角色的数值");
        PressKey(viewport, Key.Tab); await Frame();
        Check(toggle.ButtonPressed && Captions(true), "Tab 未同步打开战况按钮和敌我双方的数值");
        await Select(targeted);
        PressKey(viewport, Key.Escape); await Frame();
        Check(toggle.ButtonPressed && Captions(true), "取消指定目标时丢失手动打开的战况偏好");
        Click(viewport, toggle); await Frame();
        Check(!toggle.ButtonPressed && Captions(false), "点击战况按钮未收起所有已上场角色的数值");

        await Select(untargeted);
        Check(Captions(false), "无需指定英雄的锦囊不应自动打开战况");
        PressKey(viewport, Key.Escape); await Frame();
        await Select(targeted);
        Check(!toggle.ButtonPressed && Captions(true), "指定英雄的锦囊应临时显示双方战况，并保留手动开关的状态");
        PressKey(viewport, Key.Escape); await Frame();
        Check(!toggle.ButtonPressed && Captions(false), "Esc 取消锦囊后未恢复手动关闭的战况偏好");

        var dragTarget = hand.GetChildren().OfType<CardTile>().Single(tile => tile.Card == targeted);
        dragTarget.ForceDrag(dragTarget.GetInstanceId(), new Control { CustomMinimumSize = CardTile.NativeSize });
        await Frame();
        Check(viewport.GuiIsDragging() && Captions(true), "拖动需要指定英雄的锦囊时未显示双方战况");
        viewport.GuiCancelDrag(); await Frame();
        Check(!viewport.GuiIsDragging() && Captions(false), "拖动取消后战况没有收起");

        allies[0].Activate(); await Frame();
        Check(Captions(true), "选择我方攻击者时未显示双方战况");
        enemies[0].Activate(); await Frame();
        Check(allies[0].DisplayText.Length > 0 && enemies[0].DisplayText.Length > 0 && Captions(true),
            "攻击预览未临时显示双方战况和伤害预览");
        PressKey(viewport, Key.Escape); await Frame();
        Check(!toggle.ButtonPressed && Captions(false) && allies[0].DisplayText == "" && enemies[0].DisplayText == "",
            "取消攻击后未清除预览并恢复手动关闭的战况偏好");
        Check(deck.Hand.SequenceEqual(original.Append(targeted).Append(untargeted)), "切换战况或取消预览意外消耗了手牌");
        deck.Hand.Remove(targeted);
        deck.Hand.Remove(untargeted);
        arena.RefreshAll(); await Frame();
    }

    private static object? GetPrivate(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private static void SetPrivate(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
}
