using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	private HeroBookmark _bookmark = null!;
	private BattleBanner _banner = null!;
	private Button _battleInfo = null!;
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
		_battleInfo.Toggled += _ => RefreshBattleInfo();
		BattleDecoration.ButtonStyle(_battleInfo, "", true);
		BattleDecoration.ButtonStyle(N<Button>("LogButton"), "log");
		BattleDecoration.ButtonStyle(N<Button>("SettingsButton"), "settings");

		_recedingPanels = [
			GetNode<Control>("Margin/Root/MainRow/LeftSidebar"),
			GetNode<Control>("Margin/Root/MainRow/RightSidebar"),
			GetNode<Control>("Margin/Root/TopBar/TopContent/Tools"),
			N<Control>("DetailView")
		];
		_status.AddThemeFontSizeOverride("font_size", 17);
		var cue = BattleDecoration.Panel(new Color(BattleDecoration.Ink,.83f), 7);
		cue.ContentMarginLeft = cue.ContentMarginRight = 18;
		cue.Skew = new(-.14f,0);
		_status.AddThemeStyleboxOverride("normal",cue);
		BattleDecoration.AddHandShade(N<Control>("Battlefield"));
	}

	// 同步伏牌响应直接显示牌名，只有已公开且可等待的出牌才进入这段演出。
	private async Task AnimateCard(CardInstance card, int? battleCost = null)
	{
		AudioManager.Instance?.PlaySfx(GameSfx.PlayCard);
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
		float scale = Mathf.Clamp(view.Y * .325f / tile.Size.Y, .75f, 1.8f);
		void FaceUp()
		{
			tile.Setup(card);
			if (battleCost.HasValue) tile.SetBattleCost(battleCost.Value);
		}

		var motion = tile.CreateTween().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tile.Modulate = new Color(Colors.White, 0);
		if (_cardNotices.ReducedMotion)
		{
			FaceUp();
			tile.Position = at;
			tile.Scale = Vector2.One * scale;
			motion.TweenProperty(tile, "modulate:a", 1f, .05);
			motion.TweenInterval(.33);
		}
		else
		{
			tile.Setup(card, showBack: true);
			float direction = card.OwnerId == "ai" ? -1 : 1;
			tile.Position = at + Vector2.Down * (direction * view.Y * .21f);
			tile.Rotation = direction * .17f;
			tile.Scale = Vector2.One * (scale * .76f);
			motion.TweenProperty(tile, "modulate:a", 1f, .06);
			motion.Parallel().TweenProperty(tile, "position", at, .11);
			motion.Parallel().TweenProperty(tile, "rotation", 0f, .11);
			motion.Parallel().TweenProperty(tile, "scale", new Vector2(.035f, scale), .11).SetEase(Tween.EaseType.In);
			motion.TweenCallback(Callable.From(FaceUp));
			motion.TweenProperty(tile, "scale", Vector2.One * scale, .12).SetTrans(Tween.TransitionType.Back);
			motion.TweenInterval(.15);
		}
		motion.TweenProperty(tile, "modulate:a", 0f, .09);
		await ToSignal(motion, Tween.SignalName.Finished);
		tile.QueueFree();
	}

	private string BattleHint
	{
		set
		{
			_hintTween?.Kill();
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

	private void RefreshBattleInfo()
	{
		var acting = _resolvingAction || _activePoses > 0;
		if (acting) _bookmark.Collapse();
		var placing = _pendingHero != null;
		var selecting = _draggingTargetCard || (_pendingCard != null ? RequiresUnitTarget(_pendingCard.Definition) : _allyIndex >= 0);
		// 只由按钮保存常驻偏好。进出预览、部署和动作都不反写该偏好。
		var show = !acting && !placing && (_battleInfo.ButtonPressed || selecting);
		var allowSkill = !acting && !placing && _pendingCard == null && !_draggingTargetCard;
		foreach (var slot in _allies.Concat(_enemies)) slot.SetBattleInfo(show, allowSkill);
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
		}
	}
}
