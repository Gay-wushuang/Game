using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	private HeroBookmark _bookmark = null!;
	private BattleBanner _banner = null!;
	private Button _battleInfo = null!;
	private Button _cancelAction = null!;
	private CheckButton _doubleRightSkill = null!;
	private UnitSlot? _lastRightHero;
	private bool _consumedRightPress;
	private Control[] _recedingPanels = [];
	private Tween? _hudTween, _hintTween;
	private bool _draggingTargetCard, _hudRecessed;
	private int _activePoses;

	private void SetupBattleHud()
	{
		var reducedMotion = N<CheckButton>("ReducedCardMotion");
		_cardNotices.ReducedMotion = reducedMotion.ButtonPressed;
		reducedMotion.Toggled += value => _cardNotices.ReducedMotion = value;
		_bookmark = HeroBookmark.Attach(N<Button>("HeroBag"), N<GridContainer>("HeroList"));
		_banner = BattleBanner.Attach(N<Label>("Title"));
		_battleInfo = N<Button>("BattleInfo");
		_battleInfo.TooltipText = "Tab 切换战况，查看双方数值和我方技能";
		_battleInfo.Toggled += _ =>
		{
			if (_relief != null) RefreshReliefHud();
			RefreshBattleInfo();
		};
		BattleDecoration.ButtonStyle(_battleInfo, "", true);
		var tools = _battleInfo.GetParent<Container>();
		_cancelAction = new Button
		{
			Name = "CancelBattleSelection", Text = "取消选择",
			TooltipText = "取消当前选择。也可以按右键或 Esc。", Visible = false
		};
		AcademyStyle.Button(_cancelAction, hud:true, compact:true);
		tools.AddChild(_cancelAction);
		tools.MoveChild(_cancelAction, _battleInfo.GetIndex());
		_cancelAction.Pressed += () =>
		{
			if (!BattleInputLocked && HasBattleSelection) CancelSelection();
		};
		BattleDecoration.ButtonStyle(N<Button>("LogButton"), "log");
		BattleDecoration.ButtonStyle(N<Button>("SettingsButton"), "settings");

		_recedingPanels = [
			GetNode<Control>("Margin/Root/MainRow/LeftSidebar"),
			GetNode<Control>("Margin/Root/MainRow/RightSidebar"),
			GetNode<Control>("Margin/Root/TopBar/TopContent/Tools"),
			N<Control>("DetailView")
		];
		_status.AddThemeFontSizeOverride("font_size", 20);
		_status.AddThemeConstantOverride("line_spacing", 3);
		_status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_status.SizeFlagsHorizontal = SizeFlags.Expand | SizeFlags.ShrinkBegin;
		_status.AddThemeColorOverride("font_color", AcademyStyle.Paper);
		var cue = BattleDecoration.Panel(new Color(BattleDecoration.Ink,.83f), 7);
		cue.ContentMarginLeft = cue.ContentMarginRight = 18;
		cue.Skew = new(-.14f,0);
		_status.AddThemeStyleboxOverride("normal",cue);
		BattleDecoration.AddHandShade(N<Control>("Battlefield"));
	}

	// 同步伏牌响应直接显示牌名，只有已公开且可等待的出牌才进入这段演出。
	private async Task AnimateCard(CardInstance card, int? battleCost = null)
	{
		if (card.Definition.card_kind == CardDefinition.CardKind.Passive && !card.FaceUp) return;
		var profile = _cardNotices.Profile;
		var style = profile.Resolve(BattleFeedback.Kind.Trigger, "card_play", card.Definition);
		var speed = style.Lifetime / .47;
		AudioManager.Instance?.PlaySfx(GameSfx.PlayCard);
		if (!style.Enabled) return;
		var tile = _cardScene.Instantiate<CardTile>();
		tile.Name = "PlayedCard";
		tile.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
		tile.MouseFilter = MouseFilterEnum.Ignore;
		tile.FocusMode = FocusModeEnum.None;
		tile.ZIndex = 200;
		AddChild(tile);
		var view = GetViewportRect().Size;
		tile.Size = CardTile.NativeSize;
		tile.PivotOffset = tile.Size / 2;
		var at = (view * new Vector2(.5f,.465f) - tile.PivotOffset).Round();
		float scale = Mathf.Clamp(view.Y * .325f / tile.Size.Y * style.Scale, .75f, 1.8f);
		void FaceUp()
		{
			tile.Setup(card);
			if (battleCost.HasValue) tile.SetBattleCost(battleCost.Value);
		}

		var motion = tile.CreateTween().SetTrans(profile.play_transition).SetEase(Tween.EaseType.Out);
		tile.Modulate = new Color(Colors.White, 0);
		if (_cardNotices.ReducedMotion)
		{
			FaceUp();
			tile.Position = at;
			tile.Scale = Vector2.One * scale;
			motion.TweenProperty(tile, "modulate:a", 1f, .05 * speed);
			motion.TweenInterval(.33 * speed);
		}
		else
		{
			tile.Setup(card, showBack: true);
			float direction = card.OwnerId == "ai" ? -1 : 1;
			tile.Position = at + Vector2.Down * (direction * view.Y * profile.play_travel) + style.Travel;
			tile.Rotation = direction * profile.play_rotation;
			tile.Scale = Vector2.One * (scale * .76f);
			motion.TweenProperty(tile, "modulate:a", 1f, .06 * speed);
			motion.Parallel().TweenProperty(tile, "position", at, .11 * speed);
			motion.Parallel().TweenProperty(tile, "rotation", 0f, .11 * speed);
			motion.Parallel().TweenProperty(tile, "scale", new Vector2(.035f, scale), .11 * speed).SetEase(Tween.EaseType.In);
			motion.TweenCallback(Callable.From(FaceUp));
			motion.TweenProperty(tile, "scale", Vector2.One * scale, .12 * speed).SetTrans(profile.open_transition);
			motion.TweenInterval(.15 * speed);
		}
		motion.TweenProperty(tile, "modulate:a", 0f, .09 * speed);
		await ToSignal(motion, Tween.SignalName.Finished);
		tile.QueueFree();
	}

	private string BattleHint
	{
		set
		{
			_hintTween?.Kill();
			// Expand 保留工具区的位置，底色只跟随实际文案。长提示在左右工具之间换行。
			var width = _status.GetThemeFont("font").GetStringSize(value, fontSize: _status.GetThemeFontSize("font_size")).X;
			var available = _status.GetParent<Container>().Size.X - N<Label>("Title").GetCombinedMinimumSize().X
				- N<Control>("BattleInfo").GetParent<Container>().GetCombinedMinimumSize().X - 68;
			_status.CustomMinimumSize = new(Mathf.Min(Mathf.Ceil(width) + 42, available > 0 ? available : 850), 38);
			_status.Text = value;
			_status.Modulate = Colors.White;
			// 选位和指定目标的提示保留到玩家做出决定。
			if (_pendingHero != null || _pendingCard != null || _allyIndex >= 0 || _battle.IsFinished) return;
			_hintTween = CreateTween();
			_hintTween.TweenInterval(3);
			_hintTween.TweenProperty(_status, "modulate:a", 0f, .24);
		}
	}

	private static bool RequiresUnitTarget(CardDefinition definition) =>
		definition.card_kind != CardDefinition.CardKind.Passive &&
		(NeedsSource(definition) || definition.target_kind is not
			(CardDefinition.TargetKind.None or CardDefinition.TargetKind.AllEnemies or CardDefinition.TargetKind.SelectCards));

	private void RefreshBookmark() =>
		_bookmark.Refresh(_heroBag.Count, RequiresHeroDeployment(), BattleInputLocked || _pendingHero != null);

	private UnitSlot.SkillPrompt SkillPromptFor(UnitSlot slot)
	{
		if (slot.Unit is not { Alive: true, Definition: HeroDefinition { skill_ids.Length: > 0 } hero } unit) return default;
		if (_skillAim is { } aim && aim.Actor == unit)
			return new("取消", $"取消选择{hero.SkillName(aim.Skill)}的目标（Esc）", false, false);
		var details = new string[hero.skill_ids.Length];
		var minCost = int.MaxValue;
		var usableCost = int.MaxValue;
		for (var i = 0; i < details.Length; i++)
		{
			var cost = hero.SkillCost(i);
			minCost = System.Math.Min(minCost, cost);
			var error = HeroSkillError(unit, i, false, checkTarget: false);
			if (error.Length == 0) usableCost = System.Math.Min(usableCost, cost);
			var state = error.Length > 0 ? error : hero.NeedsEnemy(i) ? "可释放 · 选择敌人" : "可释放";
			details[i] = $"{(i == 0 ? "Q" : "E")}  {hero.SkillName(i)} · {cost} 费 · 冷却 {hero.CooldownAt(unit.Star, HasPriestLeader, i)} 回合\n{state}";
		}
		var available = usableCost != int.MaxValue;
		var label = available ? details.Length > 1 ? "Q/E 技能" : $"Q 技能 {usableCost}费"
			: PlayerHeroesRestricted ? "囚笼" : unit.CeasefireTurns > 0 ? $"沉默 {unit.CeasefireTurns}"
			: unit.RuntimeInts.TryGetValue("dormant", out var dormant) && dormant > 0 ? $"沉寂 {dormant}"
			: unit.Cooldown > 0 ? $"冷却 {unit.Cooldown}" : _ap < minCost ? "行动力不足" : "暂不可用";
		if (available && _allyIndex != slot.SlotIndex) label = $"技能 {usableCost}费";
		// 行动力耗尽仍可使用免费技能，让玩家在点「结束回合」前看到它。
		var pinned = _skillAim == null && (_battleInfo.ButtonPressed || _ap == 0 && available);
		var tooltip = string.Join("\n", details);
		if (_doubleRightSkill.ButtonPressed) tooltip += "\n双击右键打开技能";
		return new(label, tooltip, !available, pinned);
	}

	private void RefreshBattleInfo()
	{
		var acting = _resolvingAction || _activePoses > 0;
		_cancelAction.Visible = !acting && !_battle.IsFinished && _reliefPick == null && HasBattleSelection;
		if (acting) _bookmark.Collapse();
		var placing = _pendingHero != null;
		var selecting = _draggingTargetCard || (_pendingCard != null ? RequiresUnitTarget(_pendingCard.Definition) : _allyIndex >= 0);
		bool compact = UseCompactReliefHud && !UseReliefOpening;
		// 只由按钮保存常驻偏好。进出预览、部署和动作都不反写该偏好。
		var show = _reliefPick != null || (!acting && !placing && (_battleInfo.ButtonPressed || selecting || compact));
		var allowSkill = !acting && !placing && _pendingCard == null && !_draggingTargetCard &&
			!_choosingOrder && _reliefPick == null && !_battle.IsFinished;
		var enemyRestricted = _battle.HeroActionsRestricted("ai");
		var opening = UseReliefOpening;
		var aimedCard = !acting && !_draggingTargetCard && _pendingCard is { } card &&
			(card.Definition.target_kind == CardDefinition.TargetKind.AllyHero ||
			 card.Definition.target_kind == CardDefinition.TargetKind.Enemy && !NeedsSource(card.Definition))
			&& card.Definition.card_kind != CardDefinition.CardKind.Passive ? card : null;
		foreach (var slot in _allies)
		{
			var prompt = allowSkill && (_battleInfo.ButtonPressed || _allyIndex == slot.SlotIndex || _ap == 0) ? SkillPromptFor(slot) : default;
			slot.SetBattleInfo(opening ? OpeningShowStats(slot) : show, allowSkill, PlayerHeroesRestricted, _battle.Turn, prompt, compact);
			slot.SetCardTargetHints(aimedCard);
		}
		foreach (var slot in _enemies)
		{
			slot.SetBattleInfo(opening ? OpeningShowStats(slot) : show, allowSkill, enemyRestricted, _battle.Turn, compactCaption:compact);
			slot.SetCardTargetHints(aimedCard);
		}
		_hand.SetDeploying(placing || acting);
		_turnControl.SetDeploying(placing || acting);
		if (_hudRecessed == acting) return;
		_hudRecessed = acting;
		_hudTween?.Kill();
		_hudTween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		foreach (var panel in _recedingPanels)
		{
			panel.MouseBehaviorRecursive = acting ? MouseBehaviorRecursiveEnum.Disabled : MouseBehaviorRecursiveEnum.Inherited;
			_hudTween.TweenProperty(panel, "modulate:a", acting ? .08f : 1f, acting ? .12 : .18);
		}
	}

	private bool HasBattleSelection =>
		_pendingCard != null || _pendingHero != null || _allyIndex >= 0 || _enemyIndex >= 0 || _skillAim != null || _choosingOrder;

	private void HandleBattleRightClick(InputEventMouseButton click)
	{
		if (!click.Pressed)
		{
			if (_consumedRightPress) GetViewport().SetInputAsHandled();
			_consumedRightPress = false;
			return;
		}
		_consumedRightPress = false;
		if (BattleInputLocked || _activePoses > 0 || _reliefPick != null || _passiveGate.Expanded ||
			GetViewport().GuiIsDragging() || GetChildren().OfType<Window>().Any(window => window.Visible))
		{
			_lastRightHero = null;
			return;
		}

		UnitSlot? hero = null;
		for (Node? hovered = GetViewport().GuiGetHoveredControl(); hovered != null; hovered = hovered.GetParent())
		{
			if (hovered is not UnitSlot slot) continue;
			if (slot.Side == "ally" && slot.Unit is { Alive: true, Definition: HeroDefinition { skill_ids.Length: > 0 } })
				hero = slot;
			break;
		}
		bool skills = _doubleRightSkill.ButtonPressed && click.DoubleClick && hero != null && hero == _lastRightHero;
		_lastRightHero = skills || _bookmark.Expanded ? null : hero;
		if (_bookmark.Expanded) _bookmark.Collapse();
		else if (skills && CanChooseSkill)
		{
			ContextSkillRequested(hero!);
			RefreshSelection();
		}
		else if (HasBattleSelection) CancelSelection();
		else if (_rightSidebar.ShowingDetail) _rightSidebar.ShowCommanderOverview();
		else if (hero == null) return;

		_consumedRightPress = true;
		GetViewport().SetInputAsHandled();
	}

	// 玩家直接触发的部署、技能不经过 RunBattleAction，可能和下一个动作衔接。
	private async Task PresentPose(Task animation)
	{
		_activePoses++;
		RefreshBattleInfo();
		try { await animation; }
		finally
		{
			_activePoses--;
			if (IsInsideTree()) RefreshBattleInfo();
			if (IsInsideTree() && _relief != null) RefreshReliefHud();
		}
	}
}
