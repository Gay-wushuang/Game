using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena : Control
{
	[Export] public TrainingContent content { get; set; } = null!;
	private PackedScene _slotScene = null!, _cardScene = null!;
	private Label _status = null!; private HandFan _hand = null!; private BattleRightSidebar _rightSidebar = null!; private TurnControl _turnControl = null!; private PassiveGate _passiveGate = null!;
	private readonly DeckState _deck = new(), _aiDeck = new();
	private BattleState _battle = null!; private CardResolver _cardResolver = null!; private readonly PassiveTriggerResolver _passiveResolver = new();
	private readonly List<UnitSlot> _allies = [], _enemies = [];
	private readonly List<HeroCardInstance> _heroBag = [], _aiHeroBag = [];
	private readonly List<string> _logs = [];
	private HeroCardInstance? _pendingHero; private CardInstance? _pendingCard;
	private CardSelectionTransaction? _cardSelection; private AcceptDialog _cardChoiceDialog = null!; private ItemList _cardChoiceList = null!; private int _cardChoiceMax;
	private int _pendingCardTarget = -1, _allyIndex = -1, _enemyIndex = -1, _ap = BattleState.DefaultActionPoints, _turn = 1;
	private string _leaderId = "", _freeCardId = ""; private int _leaderTurns; private bool _cancelNextEnemyEffect, _playerDeployedThisTurn, _aiDeployedThisTurn;
	private readonly List<(string Kind, object Target, UnitSlot? Slot)> _testTargets = [];
	private BattleBgm _bgm = null!;
	private bool _debugBgmEnabled;
	private bool _resolvingAction;
	private bool BattleInputLocked => _resolvingAction || _battle.IsFinished;
	private bool _playerBattlePhaseSkipped
	{
		get => _battle.RuntimeFlags.Contains("skip_player_battle_phase");
		set { if (value) _battle.RuntimeFlags.Add("skip_player_battle_phase"); else _battle.RuntimeFlags.Remove("skip_player_battle_phase"); }
	}
	private AcceptDialog _resultDialog = null!;
	private Button _nextStageButton = null!;
	private BattleScenario? _scenario;
	private BattleRuleset _rules = new();
	private bool _roundLimitReached;
	private bool _forfeited;
	private int _apMaximum = BattleState.DefaultActionPoints;
	private string _runId = "";
	private IReadOnlyDictionary<string, string> _research = new Dictionary<string, string>();
	private ulong _battleStartedAt;
	private long _elapsedBeforeResume;
	private string BattleTitle => _scenario?.Name ?? StoryRun.CurrentStage?.Name ?? "训练场";
	private long BattleElapsedSeconds => _elapsedBeforeResume + (long)((Time.GetTicksMsec() - _battleStartedAt) / 1000);

	public override void _Ready()
	{
		content.cards = CardCatalog.Load();
		_battle = new(_deck, _aiDeck, 20260817); _cardResolver = new();
		ValidateCardScripts();
		_slotScene = GD.Load<PackedScene>("res://scenes/components/unit_slot.tscn"); _cardScene = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn");
		_status = GetNode<Label>("%Status"); _hand = GetNode<HandFan>("%Hand"); _rightSidebar = GetNode<BattleRightSidebar>("%ContentHost"); _turnControl = GetNode<TurnControl>("%TurnControl"); _passiveGate = GetNode<PassiveGate>("%PassiveGate"); _passiveGate.DetailRequested += ShowCardDetail;
		_battle.Events.Subscribe(BattleEvent.BattleEnded, HandleBattleEnd); BuildCardChoiceDialog();
		var pendingSave = GameSaveManager.Instance.ConsumePendingLoad();
		if (pendingSave != null)
		{
			BattleScenarioSession.Clear();
			StoryRun.RestoreBattle(pendingSave.CampaignSlot, pendingSave.StageId);
		}
		_scenario = BattleScenarioSession.Current;
		BuildResultDialog();
		ApplyBattleVisuals(); ConnectControls(); CreateSlots(); ResetTraining(); _bgm = new BattleBgm(); AddChild(_bgm);
		if (pendingSave != null) RestoreSave(pendingSave);
		if (_scenario != null || !StoryRun.IsTraining) ConfigureScenarioControls();
		if (DisplayServer.GetName() != "headless") { AudioManager.Instance?.StopMusic(); AudioManager.Instance?.PlaySfx(GameSfx.Horn); _bgm.Start(); PlayShuffleAfterTransition(); }
	}
	private void ApplyBattleVisuals()
	{
		TextureFilter = TextureFilterEnum.Nearest;
		var background = AcademyArt.Background(AcademyArt.Encounter());
		background.SelfModulate = new Color(.73f, .77f, .86f);
		GetNode<Control>("BackgroundLayer").AddChild(background);
		foreach (var path in new[] { "Margin/Root/MainRow/CenterColumn/Battlefield", "Margin/Root/MainRow/CenterColumn/HandArea", "Margin/Root/MainRow/RightSidebar", "Margin/Root/MainRow/LeftSidebar/LeftMargin/LeftContent/FactionPanel" })
		{
			var frame = AcademyArt.Box("panel_outer", 0);
			frame.ModulateColor = new Color(1, 1, 1, path.EndsWith("Battlefield", StringComparison.Ordinal) ? .36f : .91f);
			GetNode<PanelContainer>(path).AddThemeStyleboxOverride("panel", frame);
		}
		var fieldMargin = GetNode<MarginContainer>("Margin/Root/MainRow/CenterColumn/Battlefield/BattleMargin");
		var decoration = new BattleDecoration { ShowBehindParent = true };
		fieldMargin.AddChild(decoration);
		var commander = GetNode<PanelContainer>("Margin/Root/MainRow/RightSidebar/RightMargin/RightContent/ContentHost/CommanderOverview");
		commander.AddThemeStyleboxOverride("panel", AcademyArt.Box("panel_inner", 14));
		var top = GetNode<MarginContainer>("Margin/Root/TopBar");
		var backing = new Panel { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true };
		backing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		backing.AddThemeStyleboxOverride("panel", AcademyArt.Box("panel_inner", 0));
		top.AddChild(backing);
		// Leave the title clear of the frame's corner rivets.
		var title = N<Label>("Title");
		var padding = new StyleBoxEmpty { ContentMarginLeft = 18 };
		title.AddThemeStyleboxOverride("normal", padding);
		AcademyArt.BattleButton(N<Button>("LogButton"), "log");
		AcademyArt.BattleButton(N<Button>("SettingsButton"), "settings");
		AcademyArt.BattleButton(N<Button>("HeroBag"), "heroes");
		AcademyArt.BattleButton(N<Button>("DrawPile"), "draw");
		AcademyArt.BattleButton(N<Button>("DiscardPile"), "discard");
		AcademyArt.BattleButton(N<Button>("CatalogButton"), "deck");
		foreach (var dialog in GetChildren().OfType<AcceptDialog>())
		{
			dialog.AddThemeStyleboxOverride("panel", AcademyArt.Box("panel_outer", 16));
			AcademyArt.BattleButton(dialog.GetOkButton());
			foreach (var button in dialog.FindChildren("*", "Button", true, false).OfType<Button>())
				if (button.GetType() == typeof(Button)) AcademyArt.BattleButton(button);
		}
	}

	public override void _ExitTree() => _cardResolver?.Dispose();
	private void PlayShuffleAfterTransition()
	{
		var router = SceneRouter.Instance;
		if (router.IsTransitioning)
		{
			Action handler = null!;
			handler = () => { AudioManager.Instance?.PlaySfx(GameSfx.Shuffle); router.TransitionCompleted -= handler; };
			router.TransitionCompleted += handler;
		}
		else AudioManager.Instance?.PlaySfx(GameSfx.Shuffle);
	}
	public override void _UnhandledInput(InputEvent input)
	{
		if (BattleInputLocked) return;
		if (input is InputEventKey { Pressed: true, Echo: false } key)
		{
			if (key.Keycode == Key.F1) { _debugBgmEnabled = !_debugBgmEnabled; GetViewport().SetInputAsHandled(); return; }
			if (_debugBgmEnabled && key.Keycode == Key.Kp1) { _bgm?.ActivateLayer(); GetViewport().SetInputAsHandled(); return; }
			if (_debugBgmEnabled && key.Keycode == Key.Kp2) { _bgm?.TriggerClimax(); GetViewport().SetInputAsHandled(); return; }
		}
		if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
		{
			if (_pendingHero != null || _pendingCard != null || _allyIndex >= 0 || _enemyIndex >= 0) CancelSelection();
			GetViewport().SetInputAsHandled();
			return;
		}
		if (input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
		if (_pendingHero != null || _pendingCard != null || _allyIndex >= 0 || _enemyIndex >= 0) { CancelSelection(); GetViewport().SetInputAsHandled(); return; }
		if (_rightSidebar.ShowingDetail) { _rightSidebar.ShowCommanderOverview(); GetViewport().SetInputAsHandled(); }
	}
	private void ValidateCardScripts()
	{
		if (content.cards.Count != CardCatalog.V2ExpectedCount) throw new InvalidOperationException($"V2卡牌目录数量错误：{content.cards.Count}，预期 {CardCatalog.V2ExpectedCount}");
		foreach (var card in content.cards) { if (card.logic_mode != "LUA" || string.IsNullOrWhiteSpace(card.lua_script)) throw new InvalidOperationException($"{card.display_name}没有独立Lua入口"); if (!_cardResolver.ValidateLua(card.lua_script, out var error)) throw new InvalidOperationException($"{card.display_name} Lua校验失败：{error}"); }
	}
	private T N<T>(string name) where T : Node => GetNode<T>('%' + name);
	private void ConnectControls()
	{
		N<Control>("Battlefield").GuiInput += HandleBattlefieldBlankInput;
		N<Control>("Hand").GuiInput += HandleBattlefieldBlankInput;
		N<Button>("HeroBag").Pressed += OpenHeroBag; N<Button>("DrawPile").Pressed += () => ShowPile("抽牌堆", _deck.DrawPile);
		N<Button>("DiscardPile").Pressed += () => ShowPile("弃牌堆", _deck.DiscardPile); N<Button>("CatalogButton").Pressed += ShowCatalog;
		N<Button>("EndTurnButton").Pressed += async () => await RunBattleAction(EndTurn);
		N<Button>("LogButton").Pressed += () => N<AcceptDialog>("LogDialog").PopupCenteredRatio(.72f); N<Button>("SettingsButton").Pressed += () => { if (!_resolvingAction) N<AcceptDialog>("SettingsDialog").PopupCenteredRatio(.56f); };
		N<Button>("ResetButton").Pressed += () => { N<AcceptDialog>("SettingsDialog").Hide(); ResetTraining(); };
		N<CheckButton>("DummyMode").Toggled += _ => ResetTraining(); N<CheckButton>("TestMode").Toggled += TestModeToggled;
		N<Button>("OpenTestEditor").Pressed += OpenTestEditor; N<OptionButton>("Category").ItemSelected += i => LoadTestCategory((int)i); N<OptionButton>("Target").ItemSelected += i => LoadTestTarget((int)i);
		N<Button>("ApplyTestValues").Pressed += ApplyTestValues;
		N<Button>("ReloadLuaButton").Pressed += ReloadCardScripts;
		N<Button>("SaveExitButton").Pressed += SaveAndExit;
		N<Button>("SaveManagerButton").Pressed += OpenSaveManager;
	}
	private async Task RunBattleAction(Func<Task> action)
	{
		if (BattleInputLocked) return;
		_resolvingAction = true;
		_battle.PlayerActionPoints = _ap;
		_turnControl.SetDisabled(true);
		N<Button>("HeroBag").Disabled = true;
		N<Button>("SettingsButton").Disabled = true;
		try { await action(); }
		finally
		{
			_resolvingAction = false;
			if (IsInsideTree())
			{
				N<Button>("SettingsButton").Disabled = false;
				if (!_battle.IsFinished)
				{
					_turnControl.SetDisabled(false);
					N<Button>("HeroBag").Disabled = false;
				}
			}
		}
	}
	private void BuildCardChoiceDialog()
	{
		_cardChoiceDialog = new AcceptDialog { Title = "选择卡牌", MinSize = new(520, 420) }; AddChild(_cardChoiceDialog);
		_cardChoiceList = new ItemList { SelectMode = ItemList.SelectModeEnum.Multi, CustomMinimumSize = new(500, 340), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
		_cardChoiceDialog.AddChild(_cardChoiceList); _cardChoiceDialog.Confirmed += ConfirmCardChoices; _cardChoiceDialog.Canceled += () => CancelSelection();
	}
	private static bool UsesCompositeSelection(CardDefinition definition) => definition.target_kind is CardDefinition.TargetKind.SelectCardsAndEnemies or CardDefinition.TargetKind.SelectOpponentDiscard or CardDefinition.TargetKind.SelectOpponentHand;
	private void BeginCompositeSelection(CardInstance card, UnitSlot source)
	{
		_cardSelection = new() { CardInstanceId = card.InstanceId, OwnerId = "player", Phase = "CARDS", SourceSlot = source.SlotIndex };
		_cardChoiceList.Clear(); IEnumerable<CardInstance> pool; _cardChoiceMax = 1;
		if (card.Definition.target_kind == CardDefinition.TargetKind.SelectCardsAndEnemies) { pool = _deck.DiscardPile; _cardChoiceMax = 3; }
		else if (card.Definition.target_kind == CardDefinition.TargetKind.SelectOpponentDiscard) { pool = _aiDeck.DiscardPile.TakeLast(3); _cardChoiceMax = source.Unit!.Star >= 5 ? 3 : source.Unit.Star >= 4 ? 2 : 1; }
		else { pool = _aiDeck.Hand; _cardChoiceMax = source.Unit!.Star >= 3 ? 2 : 1; }
		foreach (var candidate in pool) { var index = _cardChoiceList.AddItem($"{candidate.Definition.display_name}　AP {candidate.CurrentCost()}"); _cardChoiceList.SetItemMetadata(index, candidate.InstanceId); }
		if (_cardChoiceList.ItemCount == 0) { _status.Text = "没有可选择的卡牌"; _cardSelection = null; return; }
		_cardChoiceDialog.DialogText = $"选择1至{_cardChoiceMax}张"; _cardChoiceDialog.PopupCenteredRatio(.48f);
	}
	private async void ConfirmCardChoices()
	{
		if (BattleInputLocked || _cardSelection == null || _pendingCard == null) return; _cardSelection.SelectedCardIds.Clear();
		for (var i = 0; i < _cardChoiceList.ItemCount && _cardSelection.SelectedCardIds.Count < _cardChoiceMax; i++) if (_cardChoiceList.IsSelected(i)) _cardSelection.SelectedCardIds.Add(_cardChoiceList.GetItemMetadata(i).AsString());
		if (_cardSelection.SelectedCardIds.Count == 0) { _status.Text = "至少选择1张牌"; _cardChoiceDialog.PopupCenteredRatio(.48f); return; }
		if (_pendingCard.Definition.target_kind == CardDefinition.TargetKind.SelectCardsAndEnemies) { _cardSelection.Phase = "TARGETS"; _pendingCardTarget = -4; _status.Text = $"请依次选择 {_cardSelection.SelectedCardIds.Count} 个敌方目标"; return; }
		_cardSelection.IsComplete = true; _cardSelection.Phase = "COMPLETE"; await RunBattleAction(() => UseCard(_allies[_cardSelection.SourceSlot]));
	}
	private void HandleBattlefieldBlankInput(InputEvent input)
	{
		if (BattleInputLocked || input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
		if (_pendingHero != null || _pendingCard != null || _allyIndex >= 0 || _enemyIndex >= 0 || _rightSidebar.ShowingDetail) CancelSelection();
		AcceptEvent();
	}
	private void CreateSlots()
	{
		for (var i = 0; i < 5; i++) { var enemy = _slotScene.Instantiate<UnitSlot>(); enemy.Side = "enemy"; enemy.SlotIndex = i; enemy.SlotChosen += EnemyChosen; enemy.CardDropped += OnCardDropped; N<HBoxContainer>("EnemyRow").AddChild(enemy); _enemies.Add(enemy); var ally = _slotScene.Instantiate<UnitSlot>(); ally.Side = "ally"; ally.SlotIndex = i; ally.SlotChosen += AllyChosen; ally.CardDropped += OnCardDropped; ally.SkillRequested += ContextSkillRequested; N<HBoxContainer>("AllyRow").AddChild(ally); _allies.Add(ally); }
	}
	public void ResetTraining()
	{
		if (_resolvingAction) return;
		_resultDialog.Hide();
		_battleStartedAt = Time.GetTicksMsec();
		_elapsedBeforeResume = 0;
		_runId = Guid.NewGuid().ToString("N");
		_research = _scenario == null ? PlayerProgress.ReadResearchLoadout() : new Dictionary<string, string>();
		_roundLimitReached = false;
		_forfeited = false;
		var stage = StoryRun.CurrentStage;
		_rules = _scenario?.Rules ?? StoryRules(stage);
		var freeTraining = stage == null && _scenario == null;
		var dummy = freeTraining && N<CheckButton>("DummyMode").ButtonPressed;
		_heroBag.Clear(); _aiHeroBag.Clear();
		foreach (var hero in content.heroes)
		{
			_heroBag.Add(CreatePlayerHero(hero));
			if (freeTraining && !dummy) _aiHeroBag.Add(new(hero, "ai"));
		}
		if (_scenario != null)
		{
			foreach (var id in _scenario.EnemyHeroIds)
			{
				if (FindHero(id) is not { } hero) continue;
				var reserve = new HeroCardInstance(hero, "ai");
				reserve.State.Hp = reserve.State.MaxHp = Math.Max(1, reserve.State.MaxHp * _rules.EnemyHeroHealthPercent / 100);
				if (_scenario.RewardSource == "arena") reserve.State.RuntimeFlags.Add("arena_training_armor");
				_aiHeroBag.Add(reserve);
			}
		}
		var foes = (_scenario?.EnemyMonsterPaths ?? stage?.Enemies ?? []).Select(GD.Load<MonsterDefinition>).ToArray();
		_battle.ResetRandom(_scenario?.Seed ?? (stage == null ? 20260817 : 20260817 + stage.Id));
		_battle.ClearSlotUnits();
		var selectedDeck = ResolveSelectedDeck();
		_deck.Setup(selectedDeck, "player");
		_deck.Draw(_rules.PlayerDraw);
		_aiDeck.Setup(freeTraining ? selectedDeck : content.cards.Where(card => _rules.EnemyCardCodes.Contains(card.design_code)), "ai");
		_battle.RuntimeInts.Clear(); _battle.RuntimeStrings.Clear(); _battle.RuntimeFlags.Clear();
		_apMaximum = Math.Max(1, _rules.PlayerStartingAp);
		_ap = _rules.PlayerStartingAp; _turn = 1; _battle.Turn = 1; _battle.PlayerActionPoints = _ap; _battle.EnemyActionPoints = _rules.EnemyStartingAp; _battle.PlayerNextTurnBonus = 0; _battle.EnemyNextTurnBonus = 0; _battle.PlayerNextTurnActionPointsOverride = null; _battle.EnemyNextTurnActionPointsOverride = null; _battle.Passives.Clear(); _battle.ResetOutcome();
		_battle.SetReserveHeroCount("player", _heroBag.Count); _battle.SetReserveHeroCount("ai", _aiHeroBag.Count);
		_battle.PlayerZeroNextTurnActionPoints = _battle.EnemyZeroNextTurnActionPoints = false;
		_battle.CurrentPassiveEvent = null;
		_battle.PendingSummons.Clear();
		_battle.InvalidatedPassives.Clear();
		_logs.Clear(); _leaderId = _freeCardId = ""; _leaderTurns = 0; _cancelNextEnemyEffect = false; _playerDeployedThisTurn = _aiDeployedThisTurn = false; RefreshBattleTitle();
		EnableAllBattleControls();
		foreach (var s in _allies) s.SetUnit(null);
		for (var i = 0; i < _enemies.Count; i++) _enemies[i].SetUnit(i < foes.Length ? FromMonster(foes[i]) : dummy && i < content.monsters.Count ? FromMonster(content.monsters[i]) : null);
		if (_scenario != null && _aiHeroBag.Count > 0 && _enemies.FirstOrDefault(slot => slot.Unit == null) is { } openingSlot)
		{
			var openingHero = _aiHeroBag[0];
			_aiHeroBag.RemoveAt(0);
			openingSlot.SetUnit(openingHero.Deploy());
			_battle.DecrementReserveHero("ai");
		}
		foreach (var slot in _enemies)
			if (slot.Unit != null) slot.Unit.ShieldPoints += _rules.EnemyShield;
		SynchronizeBattleState();
		CancelSelection(false);
		AddLog($"[color=75d7ff]系统[/color] {(_scenario?.Rules.Description ?? stage?.Description ?? (dummy ? "三职业稻草人就位。" : "敌方持有 4 张英雄牌。"))}");
		if (_scenario == null && stage?.Rules?.Description is { Length: > 0 } rulesText)
			AddLog($"[color=ffcc66]关卡规则[/color] {rulesText}");
		_status.Text = "打开左下角的英雄牌库，选择一名英雄并点击我方空位部署";
		RefreshAll();
		if (_bgm != null && DisplayServer.GetName() != "headless")
		{
			AudioManager.Instance?.StopMusic();
			_bgm.Start();
		}
	}

	private static BattleRuleset StoryRules(StoryStage? stage)
	{
		if (stage?.Rules is { } rules) return rules;
		string[] codes = stage?.Id switch
		{
			null or 1 => [],
			2 => ["TA-003", "TA-006", "TA-009", "TP-009", "TP-002"],
			_ => ["TA-003", "TA-005", "TA-006", "TA-012", "TA-025", "TP-001", "TP-002", "TP-009"],
		};
		return new() { EnemyCardCodes = codes };
	}

	private void ConfigureScenarioControls()
	{
		foreach (var name in new[] { "DummyMode", "TestMode", "OpenTestEditor", "ReloadLuaButton" }) N<Control>(name).Hide();
		var overview = _rightSidebar.GetNode<Control>("CommanderOverview/CommanderContent");
		overview.GetNode<Label>("EnemyCommander").Text = $"{BattleTitle}\n敌方手牌";
		overview.GetNode<Label>("PlayerCommander").Text = "星轨卡牌学院\n新生指挥官";
		if (_scenario == null) return;
		N<Button>("SaveManagerButton").Hide();
		var quit = N<Button>("SaveExitButton");
		quit.Text = "认输并返回";
		quit.TooltipText = "结束本场并记录失败";
	}

	private void RefreshBattleTitle()
	{
		var limit = _rules.RoundLimit > 0 ? $"/{_rules.RoundLimit}" : "";
		N<Label>("Title").Text = $"{BattleTitle} · 第 {_turn}{limit} 回合";
	}

	private HeroCardInstance CreatePlayerHero(HeroDefinition definition)
	{
		var hero = new HeroCardInstance(definition);
		PlayerProgress.ApplyResearch(hero.State, _research);
		return hero;
	}
	private List<CardDefinition> ResolveSelectedDeck()
	{
		var selected = content.cards.Where(card => GameSaveManager.SelectedDeckIds.Contains(card.id.ToString())).ToList();
		if (selected.Count(card => card.card_kind == CardDefinition.CardKind.Active) == 10 && selected.Count(card => card.card_kind == CardDefinition.CardKind.Passive) == 5) return selected;
		return content.cards.Where(card => card.card_kind == CardDefinition.CardKind.Active).Take(10).Concat(content.cards.Where(card => card.card_kind == CardDefinition.CardKind.Passive).Take(5)).ToList();
	}
	private void SaveAndExit()
	{
		if (BattleInputLocked) return;
		if (_scenario != null)
		{
			N<AcceptDialog>("SettingsDialog").Hide();
			var confirm = new ConfirmationDialog { Title = "认输", DialogText = "认输将结束本场并记录失败。", OkButtonText = "确认认输" };
			AddChild(confirm);
			confirm.Confirmed += () =>
			{
				_forfeited = true;
				_battle.EndBattle(BattleOutcome.EnemyVictory);
				confirm.QueueFree();
			};
			confirm.Canceled += confirm.QueueFree;
			confirm.PopupCentered();
			return;
		}
		var manager = GameSaveManager.Instance;
		var save = CaptureSave();
		var empty = manager.FirstEmptySlot();
		N<AcceptDialog>("SettingsDialog").Hide();
		if (empty > 0)
		{
			if (!manager.Write(empty, save))
			{
				SystemNotice.Instance.Show("保存失败，当前对局可以继续。");
				return;
			}
			SceneRouter.Instance.ReturnTo(SceneRouter.Scenes.MainMenu);
			SystemNotice.Instance.Show($"已保存到存档 {empty}");
			return;
		}
		manager.PendingSave = save;
		manager.SavingBecauseFull = true;
		manager.PendingLoadAfterSave = 0;
		SceneRouter.Instance.GoTo(SceneRouter.Scenes.LevelSelect);
	}
	private void OpenSaveManager()
	{
		if (BattleInputLocked) return;
		GameSaveManager.Instance.PendingSave = CaptureSave(); GameSaveManager.Instance.SavingBecauseFull = false;
		N<AcceptDialog>("SettingsDialog").Hide(); SceneRouter.Instance.GoTo(SceneRouter.Scenes.LevelSelect);
	}
	public BattleSave CaptureSave()
	{
		// 未确认的选牌只是预览，续战从可重新输入的局面开始。
		return new BattleSave
		{
			CampaignSlot = StoryRun.ActiveSlot,
			StageId = StoryRun.CurrentStage?.Id ?? 0,
			RunId = _runId,
			ActionPointsMaximum = _apMaximum,
			ResearchLoadout = new(_research),
			ElapsedSeconds = BattleElapsedSeconds,
			DummyMode = N<CheckButton>("DummyMode").ButtonPressed,
			Turn = _turn,
			ActionPoints = _ap,
			EnemyActionPoints = _battle.EnemyActionPoints,
			PlayerDeployedThisTurn = _playerDeployedThisTurn,
			EnemyDeployedThisTurn = _aiDeployedThisTurn,
			PlayerNextTurnBonus = _battle.PlayerNextTurnBonus,
			EnemyNextTurnBonus = _battle.EnemyNextTurnBonus,
			PlayerNextTurnActionPointsOverride = _battle.PlayerNextTurnActionPointsOverride,
			EnemyNextTurnActionPointsOverride = _battle.EnemyNextTurnActionPointsOverride,
			PlayerZeroNextTurnActionPoints = _battle.PlayerZeroNextTurnActionPoints,
			EnemyZeroNextTurnActionPoints = _battle.EnemyZeroNextTurnActionPoints,
			LeaderId = _leaderId,
			LeaderTurns = _leaderTurns,
			FreeCardId = _freeCardId,
			CancelNextEnemyEffect = _cancelNextEnemyEffect,
			RuntimeInts = new(_battle.RuntimeInts),
			RuntimeStrings = new(_battle.RuntimeStrings),
			RuntimeFlags = new(_battle.RuntimeFlags),
			SelectedDeckIds = ResolveSelectedDeck().Select(card => card.id.ToString()).ToList(),
			PlayerHeroBagIds = _heroBag.Select(hero => hero.Definition.id.ToString()).ToList(),
			EnemyHeroBagIds = _aiHeroBag.Select(hero => hero.Definition.id.ToString()).ToList(),
			PlayerSlots = _allies.Select(slot => SaveUnit(slot.Unit)).ToList(),
			EnemySlots = _enemies.Select(slot => SaveUnit(slot.Unit)).ToList(),
			PlayerDeck = SaveDeck(_deck),
			EnemyDeck = SaveDeck(_aiDeck),
			Passives = _battle.Passives.Select(placed => new PassiveSave
			{
				OwnerId = placed.OwnerId,
				SlotIndex = placed.SlotIndex,
				Card = SaveCard(placed.Card)
			}).ToList()
		};
	}
	private void RestoreSave(BattleSave save)
	{
		var knownCards = content.cards.ToDictionary(card => card.id.ToString());
		if (CardsIn(save.PlayerDeck).Concat(CardsIn(save.EnemyDeck)).Concat(save.Passives.Select(passive => passive.Card))
			.Any(card => !knownCards.ContainsKey(card.Id)))
		{
			SystemNotice.Instance.Show("存档含有当前版本无法读取的卡牌。");
			return;
		}
		var monsters = content.monsters.ToDictionary(monster => monster.id.ToString());
		if (StoryRun.CurrentStage != null)
		{
			foreach (var path in StoryRun.Stages.SelectMany(stage => stage.Enemies).Distinct())
			{
				var monster = GD.Load<MonsterDefinition>(path);
				if (monster != null) monsters.TryAdd(monster.id.ToString(), monster);
			}
		}
		var legacyDummyMode = save.StageId == 0 && save.EnemySlots.Any(slot => slot != null && monsters.ContainsKey(slot.DefinitionId));
		N<CheckButton>("DummyMode").SetPressedNoSignal(save.DummyMode ?? legacyDummyMode);
		GameSaveManager.SelectedDeckIds.Clear(); GameSaveManager.SelectedDeckIds.AddRange(save.SelectedDeckIds);
		_turn = _battle.Turn = save.Turn;
		_elapsedBeforeResume = Math.Max(0, save.ElapsedSeconds);
		_ap = _battle.PlayerActionPoints = save.ActionPoints;
		_apMaximum = Math.Max(_ap, save.ActionPointsMaximum ?? _rules.PlayerStartingAp);
		_runId = string.IsNullOrWhiteSpace(save.RunId) ? $"legacy_{save.SavedAt}_{save.Turn}_{save.StageId}_{save.PlayerDeck.Draw.FirstOrDefault()?.InstanceId}" : save.RunId;
		_research = save.ResearchLoadout ?? _research;
		_playerDeployedThisTurn = save.PlayerDeployedThisTurn;
		_aiDeployedThisTurn = save.EnemyDeployedThisTurn;
		_leaderId = save.LeaderId;
		_leaderTurns = save.LeaderTurns;
		_freeCardId = save.FreeCardId;
		_cancelNextEnemyEffect = save.CancelNextEnemyEffect;
		_battle.EnemyActionPoints = save.EnemyActionPoints;
		_battle.PlayerNextTurnBonus = save.PlayerNextTurnBonus;
		_battle.EnemyNextTurnBonus = save.EnemyNextTurnBonus;
		_battle.PlayerNextTurnActionPointsOverride = save.PlayerNextTurnActionPointsOverride;
		_battle.EnemyNextTurnActionPointsOverride = save.EnemyNextTurnActionPointsOverride;
		_battle.PlayerZeroNextTurnActionPoints = save.PlayerZeroNextTurnActionPoints;
		_battle.EnemyZeroNextTurnActionPoints = save.EnemyZeroNextTurnActionPoints;
		_battle.Passives.Clear();
		_heroBag.Clear(); foreach (var id in save.PlayerHeroBagIds) if (FindHero(id) is { } hero) _heroBag.Add(CreatePlayerHero(hero));
		_aiHeroBag.Clear(); foreach (var id in save.EnemyHeroBagIds) if (FindHero(id) is { } hero) _aiHeroBag.Add(new(hero, "ai"));
		RestoreDeck(_deck, save.PlayerDeck, knownCards);
		RestoreDeck(_aiDeck, save.EnemyDeck, knownCards);
		_battle.RuntimeInts.Clear();
		foreach (var pair in save.RuntimeInts) _battle.RuntimeInts[pair.Key] = pair.Value;
		_battle.RuntimeStrings.Clear();
		foreach (var pair in save.RuntimeStrings) _battle.RuntimeStrings[pair.Key] = pair.Value;
		_battle.RuntimeFlags.Clear();
		_battle.RuntimeFlags.UnionWith(save.RuntimeFlags);
		for (var i = 0; i < _allies.Count; i++) _allies[i].SetUnit(i < save.PlayerSlots.Count ? LoadUnit(save.PlayerSlots[i], monsters) : null);
		for (var i = 0; i < _enemies.Count; i++) _enemies[i].SetUnit(i < save.EnemySlots.Count ? LoadUnit(save.EnemySlots[i], monsters) : null);
		foreach (var passive in save.Passives)
		{
			var definition = knownCards[passive.Card.Id];
			if (definition.card_kind != CardDefinition.CardKind.Passive) continue;
			var card = LoadCard(passive.Card, definition, CardInstance.ZoneKind.Set, faceUp: false);
			_battle.SetPassive(passive.OwnerId, passive.SlotIndex, card);
		}
		_battle.SetReserveHeroCount("player", _heroBag.Count);
		_battle.SetReserveHeroCount("ai", _aiHeroBag.Count);
		RefreshBattleTitle();
		SynchronizeBattleState();
		CancelSelection(false);
		_status.Text = "对局存档已读取";
		RefreshAll();
	}
	private static IEnumerable<CardSave> CardsIn(DeckSave deck) => deck.Draw.Concat(deck.Hand).Concat(deck.Discard).Concat(deck.Exile);
	private static DeckSave SaveDeck(DeckState deck) => new()
	{
		Draw = deck.DrawPile.Select(SaveCard).ToList(),
		Hand = deck.Hand.Select(SaveCard).ToList(),
		Discard = deck.DiscardPile.Select(SaveCard).ToList(),
		Exile = deck.ExilePile.Select(SaveCard).ToList()
	};
	private static CardSave SaveCard(CardInstance card) => new()
	{
		InstanceId = card.InstanceId, Id = card.Definition.id.ToString(), OwnerId = card.OwnerId,
		OriginalOwnerId = card.OriginalOwnerId, CostModifier = card.RuntimeCostModifier,
		CostOverride = card.RuntimeCostOverride, Cooldown = card.CooldownRemaining,
		Temporary = card.IsTemporaryCopy, ExileAtTurnEnd = card.ExileAtTurnEnd,
		ReturnToOriginalOwnerDiscardAtTurnEnd = card.ReturnToOriginalOwnerDiscardAtTurnEnd,
		EmergencyUsed = card.EmergencyUsed, FaceUp = card.FaceUp,
		RuntimeInts = new(card.RuntimeInts), RuntimeStrings = new(card.RuntimeStrings), RuntimeFlags = new(card.RuntimeFlags)
	};
	private static CardInstance LoadCard(CardSave save, CardDefinition definition, CardInstance.ZoneKind zone, bool faceUp)
	{
		var result = new CardInstance(definition, save.OwnerId, save.OriginalOwnerId, save.InstanceId)
		{
			Zone = zone, FaceUp = save.FaceUp ?? faceUp,
			RuntimeCostModifier = save.CostModifier, RuntimeCostOverride = save.CostOverride,
			CooldownRemaining = save.Cooldown, IsTemporaryCopy = save.Temporary, ExileAtTurnEnd = save.ExileAtTurnEnd,
			ReturnToOriginalOwnerDiscardAtTurnEnd = save.ReturnToOriginalOwnerDiscardAtTurnEnd, EmergencyUsed = save.EmergencyUsed
		};
		foreach (var pair in save.RuntimeInts) result.RuntimeInts[pair.Key] = pair.Value;
		foreach (var pair in save.RuntimeStrings) result.RuntimeStrings[pair.Key] = pair.Value;
		result.RuntimeFlags.UnionWith(save.RuntimeFlags);
		return result;
	}
	private static void RestoreDeck(DeckState deck, DeckSave save, IReadOnlyDictionary<string, CardDefinition> cards)
	{
		RestoreZone(deck.DrawPile, save.Draw, CardInstance.ZoneKind.Deck, false);
		RestoreZone(deck.Hand, save.Hand, CardInstance.ZoneKind.Hand, deck.OwnerId == "player");
		RestoreZone(deck.DiscardPile, save.Discard, CardInstance.ZoneKind.Discard, true);
		RestoreZone(deck.ExilePile, save.Exile, CardInstance.ZoneKind.Exile, true);

		void RestoreZone(List<CardInstance> pile, List<CardSave> savedPile, CardInstance.ZoneKind zone, bool faceUp)
		{
			pile.Clear();
			pile.AddRange(savedPile.Select(card => LoadCard(card, cards[card.Id], zone, faceUp)));
		}
	}
	private static UnitSave? SaveUnit(UnitState? unit) => unit == null ? null : new()
	{
		DefinitionId = unit.Id, Name = unit.Name, Number = unit.Number, Type = unit.Type,
		Hp = unit.Hp, MaxHp = unit.MaxHp, Attack = unit.Attack, Exp = unit.Exp, ExpToStar = unit.ExpToStar, Star = unit.Star,
		Cooldown = unit.Cooldown, RetaliationRatio = unit.RetaliationRatio, HasAttacked = unit.HasAttackedThisTurn,
		SkillTurns = unit.SkillTurns, TauntTurns = unit.TauntTurns, DebuffTurns = unit.DebuffTurns,
		ShieldRatio = unit.ShieldRatio, ShieldTurns = unit.ShieldTurns, FreeSelfCards = unit.FreeSelfCards,
		AttackRestore = unit.AttackRestore, LinkTurns = unit.LinkTurns, GrudgeStacks = unit.GrudgeStacks,
		GrudgeAttackPenaltyPerStack = unit.GrudgeAttackPenaltyPerStack, CeasefireTurns = unit.CeasefireTurns,
		DamageTakenMultiplier = unit.DamageTakenMultiplier, LinkedEnemy = unit.LinkedEnemy, DeathHandled = unit.DeathHandled,
		ExtraAttacksRemaining = unit.ExtraAttacksRemaining, ShieldPoints = unit.ShieldPoints, CountsForOutcome = unit.CountsForOutcome,
		TriggersHeroDeath = unit.TriggersHeroDeath, CanAttack = unit.CanAttack, CanRetaliate = unit.CanRetaliate,
		CardTargetable = unit.CardTargetable, OriginalType = unit.OriginalType, OriginalAttack = unit.OriginalAttack,
		RuntimeInts = new(unit.RuntimeInts), RuntimeStrings = new(unit.RuntimeStrings), RuntimeFlags = new(unit.RuntimeFlags)
	};
	private UnitState? LoadUnit(UnitSave? save, IReadOnlyDictionary<string, MonsterDefinition> monsters)
	{
		if (save == null) return null;
		var rabbit = save.DefinitionId == "summon_rabbit";
		var hero = FindHero(save.DefinitionId);
		var monster = monsters.GetValueOrDefault(save.DefinitionId);
		var definition = (ContentDefinition?)hero ?? monster;
		if (definition == null && !rabbit) return null;
		var result = new UnitState
		{
			Definition = definition!, Name = hero?.display_name ?? save.Name, Number = save.Number ?? hero?.character_number ?? 0, Type = save.Type,
			Hp = save.Hp, MaxHp = save.MaxHp, Attack = save.Attack, Exp = save.Exp, ExpToStar = save.ExpToStar ?? hero?.exp_to_star ?? 6, Star = save.Star,
			Cooldown = save.Cooldown, RetaliationRatio = save.RetaliationRatio ?? monster?.retaliation_ratio ?? .5f,
			HasAttackedThisTurn = save.HasAttacked, SkillTurns = save.SkillTurns, TauntTurns = save.TauntTurns, DebuffTurns = save.DebuffTurns,
			ShieldRatio = save.ShieldRatio, ShieldTurns = save.ShieldTurns, FreeSelfCards = save.FreeSelfCards, AttackRestore = save.AttackRestore,
			LinkTurns = save.LinkTurns, GrudgeStacks = save.GrudgeStacks, GrudgeAttackPenaltyPerStack = save.GrudgeAttackPenaltyPerStack,
			CeasefireTurns = save.CeasefireTurns, DamageTakenMultiplier = save.DamageTakenMultiplier, LinkedEnemy = save.LinkedEnemy,
			DeathHandled = save.DeathHandled, ExtraAttacksRemaining = save.ExtraAttacksRemaining, ShieldPoints = save.ShieldPoints,
			CountsForOutcome = !rabbit && save.CountsForOutcome, TriggersHeroDeath = !rabbit && save.TriggersHeroDeath,
			CanAttack = !rabbit && save.CanAttack, CanRetaliate = !rabbit && save.CanRetaliate, CardTargetable = !rabbit && save.CardTargetable,
			OriginalType = save.OriginalType, OriginalAttack = save.OriginalAttack
		};
		foreach (var pair in save.RuntimeInts) result.RuntimeInts[pair.Key] = pair.Value;
		foreach (var pair in save.RuntimeStrings) result.RuntimeStrings[pair.Key] = pair.Value;
		result.RuntimeFlags.UnionWith(save.RuntimeFlags);
		return result;
	}
	private HeroDefinition? FindHero(string id) => content.heroes.FirstOrDefault(hero => hero.id.ToString() == id);
	private static void s_set(UnitSlot s, UnitState? u) => s.SetUnit(u);
	private void SynchronizeBattleState()
	{
		_battle.SynchronizeUnits(
			_allies.Where(slot => slot.Unit != null).Select(slot => slot.Unit!),
			_enemies.Where(slot => slot.Unit != null).Select(slot => slot.Unit!));
		// 同步槽位索引单位，供 TryPlacePassive 验证
		for (int i = 0; i < _allies.Count; i++)
			_battle.SetSlotUnit("player", i, _allies[i].Unit);
		for (int i = 0; i < _enemies.Count; i++)
			_battle.SetSlotUnit("ai", i, _enemies[i].Unit);
	}
	private CardExecutionContext CardContext(CardInstance card, UnitState? source = null, UnitState? target = null, bool ai = false)
	{
		SynchronizeBattleState();
		return new() { State = _battle, Card = card, OwnerDeck = ai ? _aiDeck : _deck, OpponentDeck = ai ? _deck : _aiDeck, Source = source, Target = target, Selection = ai ? null : _cardSelection, DeployReserveHero = star => DeployReserveHeroFromCard(star, ai), Log = AddLog };
	}
	private static UnitState FromMonster(MonsterDefinition d) => new() { Definition = d, Name = d.display_name, Type = d.TypeName(), Hp = d.max_hp, MaxHp = d.max_hp, Attack = d.attack, Star = 1, RetaliationRatio = d.retaliation_ratio };
	private void OpenHeroBag()
	{
		var list = N<VBoxContainer>("HeroList"); Clear(list); if (_heroBag.Count == 0) list.AddChild(new Label { Text = "所有英雄均已部署。" });
		foreach (var hc in _heroBag)
		{
			var h = hc.Definition;
			var state = hc.State;
			var research = state.RuntimeStrings.GetValueOrDefault("academy_research");
			var boost = research == null ? "" : $"　研发 {research}";
			var b = new Button { Text = $"{HeroIdentity(h)} · {h.TypeName()}　HP {state.MaxHp}　攻击 {state.Attack}{boost}\n{h.description}", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
			AcademyArt.BattleButton(b);
			b.Icon = h.idle_artwork ?? h.artwork;
			b.AddThemeConstantOverride("icon_max_width", 76);
			b.AddThemeConstantOverride("h_separation", 24);
			b.Pressed += () => SelectHero(hc);
			list.AddChild(b);
		}
		N<AcceptDialog>("HeroBagDialog").PopupCenteredRatio(.62f);
	}
	public void SelectHero(HeroCardInstance hero) { if (BattleInputLocked || !_heroBag.Contains(hero)) return; if (_playerDeployedThisTurn) { _status.Text = "本回合已经部署过英雄，每回合最多上场1名"; return; } CancelSelection(false); _pendingHero = hero; _rightSidebar.ShowUnit(hero.State, false); N<AcceptDialog>("HeroBagDialog").Hide(); _status.Text = $"免费部署 {hero.Definition.display_name}：点击一个我方空位"; RefreshSelection(); }
	private async void AllyChosen(UnitSlot slot)
	{
		if (BattleInputLocked) return;
		if (_pendingHero != null) { if (_playerDeployedThisTurn) { _status.Text = "本回合已经部署过英雄"; return; } if (slot.Unit?.Alive == true) { _status.Text = "该站位已有存活英雄"; return; } var hero = _pendingHero; slot.SetUnit(hero.Deploy()); _battle.SetSlotUnit("player", slot.SlotIndex, slot.Unit); _heroBag.Remove(hero); _battle.DecrementReserveHero("player"); _playerDeployedThisTurn = true; if (_leaderId == "") { _leaderId = hero.Definition.id.ToString(); _leaderTurns = hero.Definition.CustomValue("leader_duration", 0).AsInt32(); ApplyLeaderBonus(); } else if (_leaderId == "hero_role_1" && (_leaderTurns > 0 || LeaderIsStarTwo())) { slot.Unit!.MaxHp += 50; slot.Unit.Hp += 50; } AddLog($"[color=75d7ff]免费部署[/color] {hero.Definition.display_name} 进入我方 {slot.SlotIndex + 1} 号位（本回合部署次数已用）。"); _pendingHero = null; _allyIndex = -1; _status.Text = $"{hero.Definition.display_name} 已部署，选择英雄或锦囊继续行动"; _rightSidebar.ShowUnit(slot.Unit!, false); RefreshAll(); AudioManager.Instance?.PlaySfx(GameSfx.Advance); await slot.PlayDeployAnimation(); return; }
		if (slot.Unit?.Alive != true) return;
		ShowUnitDetail(slot);
		if (_pendingCard == null && _allyIndex == slot.SlotIndex && _enemyIndex < 0) return;
		_allyIndex = slot.SlotIndex; _enemyIndex = -1;
		if (_pendingCard is { } card)
		{
			if (card.Definition.target_kind != CardDefinition.TargetKind.AllyEnemyPair && _pendingCardTarget == slot.SlotIndex)
				await RunBattleAction(() => UseCard(slot));
			else PreviewCard(slot);
		}
		else _status.Text = $"已选择 {slot.Unit.Name}；请选择敌方目标";
		RefreshSelection();
	}
	private async void EnemyChosen(UnitSlot slot)
	{
		if (BattleInputLocked || slot.Unit?.Alive != true) return;
		ShowUnitDetail(slot);
		if (_pendingCard != null)
		{
			if (_playerBattlePhaseSkipped) return;
			if (!slot.Unit.CardTargetable) { _status.Text = "该召唤物不能成为锦囊目标"; return; }
			if (_pendingCard.Definition.target_kind == CardDefinition.TargetKind.SelectCardsAndEnemies && _cardSelection?.Phase == "TARGETS")
			{
				_cardSelection.EnemySlots.Add(slot.SlotIndex);
				var count = _cardSelection.EnemySlots.Count;
				var total = _cardSelection.SelectedCardIds.Count;
				slot.SetActionPreview($"目标 {count}/{total}");
				if (count == total)
				{
					_cardSelection.IsComplete = true;
					_cardSelection.Phase = "COMPLETE";
					await RunBattleAction(() => UseCard(_allies[_cardSelection.SourceSlot]));
				}
				else _status.Text = $"继续选择目标（{count}/{total}）";
				return;
			}
			if (_pendingCard.Definition.target_kind is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair)
			{
				if (NeedsSource(_pendingCard.Definition) && (_allyIndex < 0 || _allies[_allyIndex].Unit?.Alive != true)) { _status.Text = "请先选择我方英雄"; return; }
				if (_enemyIndex == slot.SlotIndex) await RunBattleAction(() => UseEnemyCard(slot));
				else PreviewEnemyCard(slot);
			}
			return;
		}
		if (_allyIndex < 0 || _allies[_allyIndex].Unit?.Alive != true) { _status.Text = "已查看敌方英雄。先选择我方英雄，再选择攻击目标。"; return; }
		if (_enemyIndex == slot.SlotIndex) { await ConfirmAttack(); return; }
		_enemyIndex = slot.SlotIndex;
		UpdatePreview();
		RefreshSelection();
	}
	private static bool CanAttack(UnitState? unit) => unit is { Alive: true, CanAttack: true }
		&& (!unit.HasAttackedThisTurn || unit.ExtraAttacksRemaining > 0)
		&& !unit.RuntimeFlags.Contains("rest_no_attack");

	private void UpdatePreview()
	{
		var a = _allies[_allyIndex].Unit!;
		var d = _enemies[_enemyIndex].Unit!;
		var damage = PreviewHpDamage(d, BattleRules.CalculateAttackValue(a, d));
		var counter = PreviewHpDamage(a, Retaliation(a, d));
		_allies[_allyIndex].SetActionPreview($"HP {a.Hp} → {Math.Max(0, a.Hp - counter)}（反伤）");
		_enemies[_enemyIndex].SetActionPreview($"HP {d.Hp} → {Math.Max(0, d.Hp - damage)}（受击）");
		_status.Text = $"{BattleRules.GetRelation(a.Type, d.Type)}：伤害 {damage}，反伤 {counter}；再次点击目标结算";
	}

	public Task ConfirmAttack() => RunBattleAction(async () =>
	{
		if (_playerBattlePhaseSkipped) return;
		if (_allyIndex < 0 || _enemyIndex < 0) return;
		if (_ap <= 0) { _status.Text = "普通攻击需要 1 点行动点"; return; }
		var attacker = _allies[_allyIndex];
		var defender = _enemies[_enemyIndex];
		if (!CanAttack(attacker.Unit) || defender.Unit?.Alive != true) { _status.Text = "该英雄本回合无法再次攻击"; return; }
		var landed = await ResolveAttack(attacker, defender, ai: false);
		CancelSelection(false);
		if (!_battle.IsFinished) _status.Text = landed ? "攻击结算完成" : "此次攻击被阻止";
		RefreshAll();
	});

	private async Task<bool> ResolveAttack(UnitSlot attackerSlot, UnitSlot defenderSlot, bool ai)
	{
		var attacker = attackerSlot.Unit!;
		var defender = defenderSlot.Unit!;
		var defenders = ai ? _allies : _enemies;
		var attackers = ai ? _enemies : _allies;
		var defenseDeck = ai ? _deck : _aiDeck;
		var attackDeck = ai ? _aiDeck : _deck;
		var stealth = attacker.RuntimeFlags.Contains("stealth");
		if (attacker.HasAttackedThisTurn) attacker.ExtraAttacksRemaining--;
		else attacker.HasAttackedThisTurn = true;
		if (ai) _battle.EnemyActionPoints--;
		else _battle.PlayerActionPoints = --_ap;

		var attack = new PassiveEventContext
		{
			EventKey = "BEFORE_ATTACK", SourceUnit = attacker, SubjectUnit = defender, AttackTarget = defender,
			AttackTargetSlot = defenderSlot.SlotIndex,
			AliveAllySlots = defenders.Where(slot => slot.Unit?.Alive == true).Select(slot => slot.SlotIndex).ToArray(),
		};
		var blocked = !stealth && await TriggerPassive(defenders, defenseDeck, attack.EventKey, attack);
		if (!blocked && attacker.Alive)
		{
			if (attack.RedirectSlot >= 0 && attack.RedirectSlot < defenders.Count && defenders[attack.RedirectSlot].Unit?.Alive == true) defenderSlot = defenders[attack.RedirectSlot];
			else if (ai && defenders.FirstOrDefault(slot => slot.Unit is { Alive: true, TauntTurns: > 0 }) is { } taunt) defenderSlot = taunt;
			defender = defenderSlot.Unit!;
			await AnimateAttack(attackerSlot, defenderSlot);
			var retaliation = Retaliation(attacker, defender);
			var damage = await ResolveAttackHit(attacker, defenderSlot, BattleRules.CalculateAttackValue(attacker, defender), defenders, defenseDeck, stealth);
			var counter = await ResolveAttackHit(defender, attackerSlot, retaliation, attackers, attackDeck);
			if (!ai) GainExp(attacker, 2);
			AddLog($"[color=ffcc66]攻击[/color] {attacker.Name} → {defender.Name}：伤害 {damage}，反伤 {counter}。");
		}
		else AddLog($"[color=ff99aa]反制[/color] {attacker.Name} 的攻击被阻止。");
		if ((ai ? _battle.EnemyActionPoints : _ap) == 0) await CheckActionPointsZero(attackDeck.OwnerId);
		await MarkDefeated();
		attackerSlot.Refresh();
		defenderSlot.Refresh();
		return !blocked;
	}

	private async Task<int> ResolveAttackHit(UnitState source, UnitSlot targetSlot, int raw, List<UnitSlot> defenders, DeckState defenseDeck, bool skipResponses = false)
	{
		var target = targetSlot.Unit!;
		if (!target.Alive || raw <= 0) return 0;
		var amount = DamageResolution.ModifyNormalDamage(target, raw);
		var hit = new PassiveEventContext
		{
			EventKey = "BEFORE_DAMAGE", SourceUnit = source, SubjectUnit = target, AttackTarget = target,
			AttackTargetSlot = targetSlot.SlotIndex, PendingDamage = Math.Max(0, amount - target.ShieldPoints),
		};
		if (!skipResponses && await TriggerPassive(defenders, defenseDeck, hit.EventKey, hit)) return 0;
		return DamageResolution.Apply(new(source, target, null, raw), amount).FinalHpDamage;
	}

	private static int Retaliation(UnitState a, UnitState d)
	{
		if (!d.CanRetaliate || a.RuntimeFlags.Contains("retaliation_immune") || a.RuntimeFlags.Contains("stealth")) return 0;
		var amount = BattleRules.CalculateRetaliation(a, d);
		return a.Id == "hero_role_2" && a.SkillTurns > 0 ? Mathf.RoundToInt(amount * (a.Star >= 5 ? 1.2f : 1.4f)) : amount;
	}

	private static int PreviewHpDamage(UnitState target, int amount) => Math.Max(0, DamageResolution.ModifyNormalDamage(target, amount) - target.ShieldPoints);
	private async void ChooseCard(CardInstance card)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || !_deck.Hand.Contains(card)) return;
		if (card.Definition.handler_key == "HEAVENLY_REINFORCEMENT" && (_playerDeployedThisTurn || _heroBag.Count == 0 || !_allies.Any(slot => slot.Unit?.Alive != true))) { _status.Text = "天降神兵需要未使用部署次数、剩余英雄和空位"; return; }
		if (card.Definition.handler_key == "BREAKER" && _allies.Count(s => s.Unit?.Alive == true) >= _enemies.Count(s => s.Unit?.Alive == true)) { _status.Text = "破局者仅能在己方存活英雄较少时使用"; return; }
		if (!card.CanPlay) { _status.Text = $"「{card.Definition.display_name}」冷却剩余 {card.CooldownRemaining} 回合"; return; }
		ShowCardDetail(card);
		foreach (var c in _hand.GetChildren().OfType<CardTile>()) c.ClearActionPreview();
		if (card.Definition.card_kind == CardDefinition.CardKind.Passive)
		{
			if (EffectiveCost(card) > _ap) { _status.Text = "行动点不足"; return; }
			if (_pendingCard == card && _pendingCardTarget == -3) { await RunBattleAction(() => PlacePassive(card)); return; }
			PrepareCardSelection(card, -3);
			var passiveIndex = _deck.Hand.IndexOf(card);
			if (passiveIndex >= 0 && _hand.GetChild(passiveIndex) is CardTile passiveTile) passiveTile.SetActionPreview("战门", "背面设置；再次点击确认");
			_status.Text = $"被动锦囊「{card.Definition.display_name}」已预览；再次点击该牌设置到战门";
			return;
		}
		if (!NeedsSource(card.Definition) && card.Definition.target_kind is CardDefinition.TargetKind.None or CardDefinition.TargetKind.AllEnemies or CardDefinition.TargetKind.SelectCards) { if (_pendingCard == card && _pendingCardTarget == -2) await RunBattleAction(() => UseNoTargetCard(card)); else { PrepareCardSelection(card, -2); _status.Text = $"{card.Definition.display_name}：{NoTargetPreview(card)}；再次点击该牌确认"; } return; }
		var hasFreeSelfTarget = card.Definition.target_kind == CardDefinition.TargetKind.AllyHero && _allies.Any(slot => slot.Unit is { Alive: true, Id: "hero_role_3", Star: >= 5, FreeSelfCards: > 0 });
		if (EffectiveCost(card) > _ap && !hasFreeSelfTarget) { _status.Text = "行动点不足"; return; }
		PrepareCardSelection(card, -1); _status.Text = card.Definition.target_kind == CardDefinition.TargetKind.Enemy && !NeedsSource(card.Definition) ? $"锦囊「{card.Definition.display_name}」：请选择敌方英雄预览效果" : $"锦囊「{card.Definition.display_name}」：请选择我方英雄预览效果";
	}
	private static bool NeedsSource(CardDefinition definition) => definition.components.Source.Selector != "NONE" || definition.target_kind == CardDefinition.TargetKind.AllyEnemyPair;
	private void PrepareCardSelection(CardInstance card, int targetState) { _pendingCard = card; _pendingCardTarget = targetState; _pendingHero = null; _allyIndex = _enemyIndex = -1; foreach (var slot in _allies.Concat(_enemies)) slot.ClearActionPreview(); _hand.SetSelected(_deck.Hand.IndexOf(card)); }

	private async Task UseCard(UnitSlot slot)
	{
		if (_pendingCard is not { } card || slot.Unit is not { Alive: true, CardTargetable: true } unit) return;
		if (card.Definition.target_kind is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair) return;
		if (UsesCompositeSelection(card.Definition) && _cardSelection?.IsComplete != true)
		{
			BeginCompositeSelection(card, slot);
			return;
		}
		await ResolveActiveCard(card, unit, unit, ai: false);
	}
	private void PreviewCard(UnitSlot slot) { var d = _pendingCard!.Definition; var u = slot.Unit!; var effect = d.handler_key switch { "HEAL_PERCENT" => $"HP {u.Hp} → {Math.Min(u.MaxHp, u.Hp + Mathf.RoundToInt(u.MaxHp * ParamFloat(d, "max_hp_ratio", .15f)))}", "STAR_UP" => $"星级 {u.Star} → {Math.Min(6, u.Star + 1)}", "APPLY_SHIELD" => $"护盾 {u.ShieldPoints} → {u.ShieldPoints + Mathf.RoundToInt(u.MaxHp * ParamFloat(d, "max_hp_ratio", .2f))}", "APPLY_DAMAGE_ATTACK_BUFF" => $"攻击 {u.Attack} → {u.Attack + Mathf.RoundToInt(u.Attack * ParamFloat(d, "attack_increase", .25f))}", "EXTRA_ATTACK_BUFF" => $"攻击 {u.Attack} → {u.Attack + Mathf.RoundToInt(u.Attack * ParamFloat(d, "attack_increase", .1f))}；攻击次数+{Param(d, "extra_attacks", 1)}", _ => "按卡面规则结算" }; _pendingCardTarget = slot.SlotIndex; _allyIndex = slot.SlotIndex; var i = _deck.Hand.IndexOf(_pendingCard); if (i >= 0 && _hand.GetChild(i) is CardTile tile) tile.SetActionPreview(u.Name, effect); slot.SetActionPreview(effect); _status.Text = d.target_kind == CardDefinition.TargetKind.AllyEnemyPair ? "已选择我方英雄；请选择敌方英雄预览" : "效果已预览，再次点击同一英雄确认使用"; RefreshSelection(); }
	private void PreviewEnemyCard(UnitSlot slot)
	{
		var card = _pendingCard!; var unit = slot.Unit!; _enemyIndex = slot.SlotIndex;
		var effect = card.Definition.handler_key switch { "DAMAGE_STAR_ALL" => $"HP {unit.Hp} → {Math.Max(0, unit.Hp - Param(card.Definition, "damage", 15))}", "LINK_RESONANCE" when _allyIndex >= 0 => $"HP {unit.Hp} → {Math.Max(0, unit.Hp - _allies[_allyIndex].Unit!.Attack)}", "APPLY_DAMAGE_HEAL_AMPLIFY" => "本回合受到的伤害与回复提高10%", _ => "按卡面规则结算" };
		var i = _deck.Hand.IndexOf(card); if (i >= 0 && _hand.GetChild(i) is CardTile tile) tile.SetActionPreview(unit.Name, effect); slot.SetActionPreview(effect); _status.Text = "效果已预览，再次点击同一敌方英雄确认使用"; RefreshSelection();
	}

	private Task UseEnemyCard(UnitSlot slot) => _pendingCard is { } card
		? ResolveActiveCard(card, _allyIndex >= 0 ? _allies[_allyIndex].Unit : null, slot.Unit, ai: false)
		: Task.CompletedTask;

	private Task UseNoTargetCard(CardInstance card) => ResolveActiveCard(card, null, null, ai: false);

	private async Task ResolveActiveCard(CardInstance card, UnitState? source, UnitState? target, bool ai)
	{
		var owner = ai ? _aiDeck : _deck;
		var opposing = ai ? _deck : _aiDeck;
		var ownerSlots = ai ? _enemies : _allies;
		var opposingSlots = ai ? _allies : _enemies;
		var definition = card.Definition;
		var apBefore = ai ? _battle.EnemyActionPoints : _ap;
		var scoutFree = !ai && definition.target_kind == CardDefinition.TargetKind.AllyHero
			&& target is { Id: "hero_role_3", Star: >= 5, FreeSelfCards: > 0 };
		var cost = scoutFree ? 0 : ai ? AiEffectiveCost(card) : EffectiveCost(card);
		if (!owner.Hand.Contains(card) || !card.CanPlay) return;
		if (cost > apBefore || (definition.cost_mode == "VARIABLE_AP" && apBefore <= 0 && !card.IsTemporaryCopy))
		{
			if (!ai) _status.Text = "行动点不足";
			return;
		}
		if (definition.handler_key == "STAR_UP" && target?.Star >= 6)
		{
			if (!ai) _status.Text = "该英雄已达到 6 星";
			return;
		}
		if (definition.handler_key == "DESPERATE_GAMBIT" && source?.Hp <= 1)
		{
			if (!ai) _status.Text = "使用者的生命不足";
			return;
		}
		await AnimateCard(card);
		var counterable = definition.handler_key != "TRUE_DAMAGE";
		var cancelled = counterable && _battle.RuntimeFlags.Remove($"cancel_active:{owner.OwnerId}");
		if (ai && counterable && _cancelNextEnemyEffect) { _cancelNextEnemyEffect = false; cancelled = true; }
		if (!cancelled && target != null && opposingSlots.Any(slot => slot.Unit == target))
		{
			cancelled = await TriggerPassive(opposingSlots, opposing, "CARD_TARGETED", new()
			{
				EventKey = "CARD_TARGETED", SubjectOwnerId = owner.OwnerId, SubjectCard = card,
				SubjectUnit = target, SourceUnit = source,
			});
		}
		var damageBlocked = false;
		if (!cancelled && definition.handler_key == "DEAL_DAMAGE" && target is { Alive: true })
		{
			var slot = opposingSlots.FirstOrDefault(slot => slot.Unit == target);
			if (slot != null)
			{
				var damage = DamageResolution.ModifyNormalDamage(target, Param(definition, "damage", 25));
				var hit = new PassiveEventContext
				{
					EventKey = "BEFORE_DAMAGE", SourceUnit = source, SubjectUnit = target, AttackTarget = target, SubjectCard = card,
						AttackTargetSlot = slot.SlotIndex, PendingDamage = Math.Max(0, damage - target.ShieldPoints),
				};
				damageBlocked = await TriggerPassive(opposingSlots, opposing, hit.EventKey, hit);
			}
		}
		var previousStar = target?.Star ?? 0;
		if (!cancelled && !damageBlocked)
		{
			if (!_cardResolver.Resolve(CardContext(card, source, target, ai), out var error))
			{
				AddLog($"[color=ff6666]锦囊结算失败[/color] 「{definition.display_name}」：{error}");
				if (!ai) { CancelSelection(false); _status.Text = error; RefreshAll(); }
				return;
			}
			if (definition.handler_key == "CANCEL_NEXT_ACTIVE") _battle.RuntimeFlags.Add($"cancel_active:{opposing.OwnerId}");
			if (definition.handler_key == "STAR_UP" && target != null) await ApplyStarStats(target, previousStar, ai);
		}
		if (scoutFree) target!.FreeSelfCards--;
		var apAfterEffect = ai ? _battle.EnemyActionPoints : _battle.PlayerActionPoints;
		var remaining = Math.Max(0, apAfterEffect - (!cancelled && definition.handler_key == "CONSUME_AP_REFUND_NEXT" ? 0 : cost));
		if (ai) _battle.EnemyActionPoints = remaining;
		else
		{
			_battle.PlayerActionPoints = _ap = remaining;
			if (definition.id.ToString() == _freeCardId) _freeCardId = "";
		}
		owner.FinishPlayedCard(card);
		ConsumeChainDiscount(owner.OwnerId, card);
		if (cancelled || damageBlocked) await Announce(cancelled ? $"「{definition.display_name}」被抵消" : $"「{definition.display_name}」的伤害被阻止");
		else await TriggerPassive(opposingSlots, opposing, "AFTER_CARD_RESOLVE", new()
		{
			EventKey = "AFTER_CARD_RESOLVE", SubjectCard = card, SubjectOwnerId = owner.OwnerId,
		});
		if (owner.Hand.Count == 0) await TriggerPassive(ownerSlots, owner, "HAND_EMPTY", new() { EventKey = "HAND_EMPTY", SubjectOwnerId = owner.OwnerId });
		if (apBefore > 0 && (ai ? _battle.EnemyActionPoints : _ap) == 0) await CheckActionPointsZero(owner.OwnerId);
		AddLog($"[color=dd99ff]锦囊[/color] 「{definition.display_name}」{(cancelled ? "被抵消" : "已结算")}。");
		await MarkDefeated();
		if (!ai)
		{
			CancelSelection(false);
			if (!_battle.IsFinished) _status.Text = cancelled ? "锦囊被抵消" : "锦囊已结算";
		}
		RefreshAll();
	}
	private string NoTargetPreview(CardInstance card) => card.Definition.handler_key switch { "STEAL_TEMPORARY" => $"敌方手牌 {_aiDeck.Hand.Count} → {Math.Max(0, _aiDeck.Hand.Count - 1)}；我方 {_deck.Hand.Count} → {Math.Min(DeckState.HandLimit, _deck.Hand.Count + 1)}", "DISCARD_DRAW_AP" => $"弃置至多{Param(card.Definition, "discard_up_to", 3)}张其他手牌，抽{Param(card.Definition, "draw", 2)}张，行动点+{Param(card.Definition, "ap_gain", 2)}", "APPLY_GRUDGE" => $"所有敌方英雄获得{Param(card.Definition, "stacks", 3)}层怨恨", "SELECT_FROM_PILES" => $"从抽牌堆和弃牌堆获得最多{Param(card.Definition, "count", 2)}张不同卡", _ => "按卡面规则结算" };

	private async Task ApplyStarStats(UnitState unit, int previousStar, bool ai)
	{
		if (unit.Definition is not HeroDefinition hero || unit.Star == previousStar) return;
		var index = unit.Star - 1;
		var attackRoute = true;
		if (!ai && unit.Star is 1 or 4)
		{
			var dialog = N<ConfirmationDialog>("StarChoiceDialog");
			var choice = new TaskCompletionSource<bool>();
			void Attack() => choice.TrySetResult(true);
			void Health() => choice.TrySetResult(false);
			dialog.Confirmed += Attack;
			dialog.Canceled += Health;
			dialog.PopupCentered();
			attackRoute = await choice.Task;
			dialog.Confirmed -= Attack;
			dialog.Canceled -= Health;
		}
		if (unit.Star == 6 || (attackRoute && unit.Star is 1 or 4)) unit.Attack += hero.star_attack_choices[index];
		if (unit.Star == 6 || (!attackRoute && unit.Star is 1 or 4))
		{
			unit.MaxHp += hero.star_hp_choices[index];
			unit.Hp += hero.star_hp_choices[index];
			if (unit.Star == 6) unit.Type = "无职业";
		}
		if (unit.Star == 3) _bgm?.TriggerClimax();
		AudioManager.Instance?.PlaySfx(GameSfx.LevelUp);
	}
	private static int Param(CardDefinition definition, string key, int fallback) => definition.effect_params.TryGetValue(key, out Variant value) && value.VariantType == Variant.Type.Int ? value.AsInt32() : fallback;
	private static float ParamFloat(CardDefinition definition, string key, float fallback) => definition.effect_params.TryGetValue(key, out Variant value) && value.VariantType == Variant.Type.Float ? value.AsSingle() : fallback;

	private async Task PlacePassive(CardInstance card)
	{
		var gate = _battle.NextPassiveGateIndex("player");
		if (gate < 0) { _status.Text = $"战门最多放置 {BattleState.PassiveGateCapacity} 张伏牌"; return; }
		if (!_battle.TryPlacePassive("player", gate, card, out var error)) { _status.Text = error; return; }
		if (!_deck.SetPassive(card)) { _battle.RemovePassive(card); _status.Text = "被动锦囊盖放失败"; return; }
		_battle.PlayerActionPoints = _ap -= EffectiveCost(card);
		if (card.Definition.id.ToString() == _freeCardId) _freeCardId = "";
		await OnPassivePlaced(card, _deck, gate);
		CancelSelection(false);
		if (!_battle.IsFinished) _status.Text = "被动锦囊已背面设置到战门";
		RefreshAll();
	}

	private async Task OnPassivePlaced(CardInstance card, DeckState owner, int gate)
	{
		var ai = owner == _aiDeck;
		var ownSlots = ai ? _enemies : _allies;
		var enemySlots = ai ? _allies : _enemies;
		var opponent = ai ? _deck : _aiDeck;
		var placement = new PassiveEventContext { EventKey = "ON_PLACED", SubjectCard = card, SubjectOwnerId = owner.OwnerId, SubjectSlotIndex = gate };
		_battle.CurrentPassiveEvent = placement;
		if (card.Definition.trigger_keys.Contains("ON_PLACED") && !_cardResolver.Resolve(CardContext(card, ai: ai), out var error) && error != "CANCELLED")
			AddLog($"[color=ff6666]设置锦囊失败[/color] {error}");
		AddLog($"[color=99bbff]战门[/color] {(ai ? "敌方" : "我方")}背面设置了被动锦囊（第 {gate + 1} 张）。");
		await TriggerPassive(enemySlots, opponent, "PASSIVE_SET", new()
		{
			EventKey = "PASSIVE_SET", SubjectCard = card, SubjectOwnerId = owner.OwnerId, SubjectSlotIndex = gate,
		});
		if (owner.Hand.Count == 0) await TriggerPassive(ownSlots, owner, "HAND_EMPTY", new() { EventKey = "HAND_EMPTY", SubjectOwnerId = owner.OwnerId });
		if ((ai ? _battle.EnemyActionPoints : _ap) == 0) await CheckActionPointsZero(owner.OwnerId);
		await CheckEnemyEmptySlots();
		await MarkDefeated();
	}
	private void GainExp(UnitState u, int n) { u.Exp += n; AddLog($"[color=aaddff]经验[/color] {u.Name} 当前 EXP {u.Exp}；升星仅由升星牌触发。"); }
	private async Task CheckActionPointsZero(string ownerId)
	{
		var (slots, deck) = ownerId == "player" ? (_enemies, _aiDeck) : (_allies, _deck);
		await TriggerPassive(slots, deck, "ACTION_POINTS_ZERO", new PassiveEventContext { EventKey = "ACTION_POINTS_ZERO", SubjectOwnerId = ownerId });
	}
	public void DrawOne() { if (_battle.IsFinished) return; if (_deck.Hand.Count >= DeckState.HandLimit) { _status.Text = $"手牌已满（上限 {DeckState.HandLimit} 张）"; return; } var result = _deck.Draw(); if (result.Count > 0) AudioManager.Instance?.PlaySfx(GameSfx.DrawCard); _status.Text = result.Count == 0 ? "没有可抽的牌" : $"抽到「{result[0].Definition.display_name}」"; RefreshAll(); }
	public bool RequiresHeroDeployment() => !_playerDeployedThisTurn && _heroBag.Count > 0 && _allies.Any(slot => slot.Unit?.Alive != true);
	private bool RequiresAiHeroDeployment() => !_aiDeployedThisTurn && _aiHeroBag.Count > 0 && _enemies.Any(slot => slot.Unit?.Alive != true);

	private async Task EndTurn()
	{
		if (RequiresHeroDeployment()) { _status.Text = "本回合必须先部署一名英雄；英雄牌为空或战场已满时才可跳过"; return; }
		CancelSelection(false);
		AudioManager.Instance?.PlaySfx(GameSfx.NextRound);
		await FinishTurn(_allies, _deck);
		if (_battle.IsFinished) return;

		_status.Text = "敌方回合，正在结算……";
		await EnemyPhase();
		if (_battle.IsFinished) return;

		_battle.AdvanceTurn();
		await MarkDefeated();
		if (_battle.IsFinished) return;
		if (_rules.RoundLimit > 0 && _turn >= _rules.RoundLimit)
		{
			_roundLimitReached = true;
			_battle.EndBattle(BattleOutcome.EnemyVictory);
			return;
		}
		_turn = _battle.Turn;
		_deck.TickCooldowns();
		_aiDeck.TickCooldowns();
		_playerDeployedThisTurn = false;
		_playerBattlePhaseSkipped = false;
		ResetAttackFlags(_allies);
		_battle.PlayerActionPoints = _ap = CalculateNextTurnActionPoints(_battle.PlayerZeroNextTurnActionPoints, _battle.PlayerNextTurnActionPointsOverride, _battle.PlayerNextTurnBonus, _rules.PlayerStartingAp);
		_apMaximum = Math.Max(1, _ap == 0 ? _rules.PlayerStartingAp : _ap);
		_battle.PlayerZeroNextTurnActionPoints = false;
		_battle.PlayerNextTurnActionPointsOverride = null;
		_battle.PlayerNextTurnBonus = 0;
		TickStatuses();
		await TickOwnerStartStatuses("player");
		if (_battle.IsFinished) return;
		foreach (var scout in _allies.Select(slot => slot.Unit).Where(unit => unit is { Alive: true, Id: "hero_role_3" }))
		{
			_battle.PlayerActionPoints++;
			if (scout!.Star >= 5) scout.FreeSelfCards = 2;
		}
		await RunTurnStartPassives(_allies, _deck, _enemies, _aiDeck);
		if (_battle.IsFinished) return;
		await DrawOpeningHand(_allies, _deck, _enemies, _aiDeck);
		if (_battle.IsFinished) return;

		AssignFreeCard();
		_playerBattlePhaseSkipped = await TriggerPassive(_enemies, _aiDeck, "ENEMY_BATTLE_PHASE_STARTED", new()
		{
			EventKey = "ENEMY_BATTLE_PHASE_STARTED", SubjectOwnerId = "player",
		});
		if (!_playerBattlePhaseSkipped) await TriggerPassive(_allies, _deck, "ALLY_BATTLE_PHASE_STARTED");
		if (_ap == 0) await CheckActionPointsZero("player");
		await MarkDefeated();
		RefreshBattleTitle();
		if (!_battle.IsFinished) _status.Text = _playerBattlePhaseSkipped ? "本回合战斗阶段被跳过，部署后可结束回合" : "新回合：行动点恢复，自动抽牌";
		RefreshAll();
	}

	private static void ResetAttackFlags(IEnumerable<UnitSlot> slots)
	{
		foreach (var slot in slots)
		{
			if (slot.Unit == null) continue;
			slot.Unit.HasAttackedThisTurn = false;
			slot.Unit.ExtraAttacksRemaining = 0;
		}
	}

	private async Task RunTurnStartPassives(List<UnitSlot> row, DeckState owner, List<UnitSlot> oppositeRow, DeckState opponent)
	{
		await TriggerPassive(oppositeRow, opponent, "ENEMY_TURN_STARTED", new() { EventKey = "ENEMY_TURN_STARTED", SubjectOwnerId = owner.OwnerId });
		await TriggerPassive(row, owner, "ALLY_TURN_STARTED", new() { EventKey = "ALLY_TURN_STARTED", SubjectOwnerId = owner.OwnerId });
		await TriggerPassive(row, owner, "NEXT_ALLY_TURN_STARTED", new() { EventKey = "NEXT_ALLY_TURN_STARTED", SubjectOwnerId = owner.OwnerId });
		await MarkDefeated();
	}

	private async Task DrawOpeningHand(List<UnitSlot> row, DeckState owner, List<UnitSlot> oppositeRow, DeckState opponent)
	{
		var amount = owner == _deck ? _rules.PlayerDraw : _rules.EnemyDraw;
		owner.PrepareDrawPile(amount);
		var drawBlocked = await TriggerPassive(oppositeRow, opponent, "BEFORE_DRAW", new() { EventKey = "BEFORE_DRAW", SubjectOwnerId = owner.OwnerId });
		if (!drawBlocked)
		{
			var drawn = owner.Draw(amount);
			AddLog($"[color=75d7ff]回合抽牌[/color] {(owner == _deck ? "我方" : "敌方")}抽到 {drawn.Count} 张。");
			await TriggerPassive(oppositeRow, opponent, "AFTER_DRAW", new() { EventKey = "AFTER_DRAW", SubjectOwnerId = owner.OwnerId });
		}
		else AddLog("[color=ff99aa]被动锦囊[/color] 抽牌被阻止。");
		if (owner.Hand.Count == 0) await TriggerPassive(row, owner, "HAND_EMPTY", new() { EventKey = "HAND_EMPTY", SubjectOwnerId = owner.OwnerId });
		await MarkDefeated();
	}

	private async Task FinishTurn(List<UnitSlot> row, DeckState owner)
	{
		await TriggerPassive(row, owner, "ALLY_TURN_ENDED", new() { EventKey = "ALLY_TURN_ENDED", SubjectOwnerId = owner.OwnerId });
		TickOwnerEndStatuses(owner.OwnerId);
		TickGrudge(row);
		var discardProtected = _battle.PreventsDiscard(owner.OwnerId);
		var discarded = owner.DiscardRemainingHand(discardProtected);
		AddLog(discardProtected ? "[color=75d7ff]神器2[/color] 未使用手牌被保留。" : $"[color=75d7ff]回合整理[/color] 未使用的 {discarded} 张手牌进入弃牌堆。");
		if (owner == _deck) _battle.PlayerActionPoints = _ap = 0;
		else _battle.EnemyActionPoints = 0;
		await MarkDefeated();
	}
	private void CancelSelection(bool update = true) { _pendingHero = null; _pendingCard = null; _cardSelection = null; if (IsInstanceValid(_cardChoiceDialog)) _cardChoiceDialog.Hide(); _pendingCardTarget = _allyIndex = _enemyIndex = -1; _hand.SetSelected(-1); foreach (var card in _hand.GetChildren().OfType<CardTile>()) card.ClearActionPreview(); _rightSidebar.ShowCommanderOverview(); foreach (var s in _allies.Concat(_enemies)) s.ClearActionPreview(); if (update) _status.Text = "已取消选择"; RefreshSelection(); }

	private async Task EnemyPhase()
	{
		_battle.EnemyActionPoints = CalculateNextTurnActionPoints(_battle.EnemyZeroNextTurnActionPoints, _battle.EnemyNextTurnActionPointsOverride, _battle.EnemyNextTurnBonus, _rules.EnemyStartingAp);
		_battle.EnemyZeroNextTurnActionPoints = false;
		_battle.EnemyNextTurnActionPointsOverride = null;
		_battle.EnemyNextTurnBonus = 0;
		_aiDeployedThisTurn = false;
		ResetAttackFlags(_enemies);
		await TickOwnerStartStatuses("ai");
		if (_battle.IsFinished) return;
		await RunTurnStartPassives(_enemies, _aiDeck, _allies, _deck);
		if (_battle.IsFinished) return;
		await DrawOpeningHand(_enemies, _aiDeck, _allies, _deck);
		if (_battle.IsFinished) return;

		if (!N<CheckButton>("DummyMode").ButtonPressed)
		{
			if (RequiresAiHeroDeployment()) await AiDeploy();
			var skipped = await TriggerPassive(_allies, _deck, "ENEMY_BATTLE_PHASE_STARTED", new()
			{
				EventKey = "ENEMY_BATTLE_PHASE_STARTED", SubjectOwnerId = "ai",
			});
			if (!skipped) await TriggerPassive(_enemies, _aiDeck, "ALLY_BATTLE_PHASE_STARTED");
			await MarkDefeated();
			if (_battle.IsFinished) return;
			if (skipped) AddLog("[color=99bbff]被动锦囊[/color] 敌方战斗阶段被跳过。");
			else
			{
				if (_battle.EnemyActionPoints == 0) await CheckActionPointsZero("ai");
				var attacks = _rules.EnemyAttacks > 0 ? _rules.EnemyAttacks : _turn <= 4 ? 1 : 2;
				for (var i = 0; i < attacks && await AiAttack(); i++) { }
				for (var i = 0; i < _rules.EnemyCardsPerTurn && !_battle.IsFinished; i++) await AiUseCard();
			}
		}
		if (!_battle.IsFinished) await FinishTurn(_enemies, _aiDeck);
	}
	private async Task AiDeploy()
	{
		if (_battle.IsFinished || _aiDeployedThisTurn) return;
		var empty = _enemies.Where(slot => slot.Unit?.Alive != true).ToList();
		if (empty.Count == 0 || _aiHeroBag.Count == 0) return;
		var hero = _aiHeroBag[_scenario == null ? _battle.Random.Next(_aiHeroBag.Count) : 0];
		var slot = empty[_battle.Random.Next(empty.Count)];
		var unit = hero.Deploy();
		unit.ShieldPoints += _rules.EnemyShield;
		slot.SetUnit(unit);
		_battle.SetSlotUnit("ai", slot.SlotIndex, slot.Unit);
		_aiHeroBag.Remove(hero);
		_battle.DecrementReserveHero("ai");
		_aiDeployedThisTurn = true;
		await slot.PlayDeployAnimation();
		AddLog($"[color=ff8888]AI免费部署[/color] {hero.Definition.display_name} 进入敌方 {slot.SlotIndex + 1} 号位。");
	}
	private bool DeployReserveHeroFromCard(int sourceStar, bool ai)
	{
		var bag = ai ? _aiHeroBag : _heroBag; var row = ai ? _enemies : _allies;
		if ((ai ? _aiDeployedThisTurn : _playerDeployedThisTurn) || bag.Count == 0) return false; var slot = row.FirstOrDefault(s => s.Unit?.Alive != true); if (slot == null) return false;
		var hero = bag[_battle.Random.Next(bag.Count)]; var unit = hero.Deploy(); unit.Star = 1; unit.RuntimeInts["temporary_rounds"] = 2; unit.RuntimeInts["temporary_release_star"] = sourceStar; slot.SetUnit(unit); _battle.SetSlotUnit(ai ? "ai" : "player", slot.SlotIndex, unit); bag.Remove(hero); _battle.DecrementReserveHero(ai ? "ai" : "player"); if (ai) _aiDeployedThisTurn = true; else _playerDeployedThisTurn = true; AddLog($"[color=ffd75a]天降神兵[/color] {unit.Name} 临时部署到 {slot.SlotIndex + 1} 号位。"); return true;
	}

	private async Task<bool> AiAttack()
	{
		if (_battle.IsFinished || _battle.EnemyActionPoints <= 0) return false;
		var pairs = (from enemy in _enemies where CanAttack(enemy.Unit)
			from ally in _allies where ally.Unit?.Alive == true select (Attacker: enemy, Defender: ally)).ToList();
		if (pairs.Count == 0) return false;
		var advantage = pairs.Where(pair => BattleRules.GetRelation(pair.Attacker.Unit!.Type, pair.Defender.Unit!.Type) == "克制").ToList();
		var choices = advantage.Count > 0 ? advantage : pairs;
		var chosen = _scenario?.RewardSource == "arena"
			? pairs.MaxBy(pair => EvaluateAiAttack(pair.Attacker.Unit!, pair.Defender.Unit!))
			: choices[_battle.Random.Next(choices.Count)];
		await ResolveAttack(chosen.Attacker, chosen.Defender, ai: true);
		return true;
	}

	private float EvaluateAiAttack(UnitState attacker, UnitState target)
	{
		var damage = PreviewHpDamage(target, BattleRules.CalculateAttackValue(attacker, target));
		var retaliation = PreviewHpDamage(attacker, Retaliation(attacker, target));
		var lethal = target.CountsForOutcome && damage >= target.Hp ? 42f : 0f;
		var survival = retaliation >= attacker.Hp && lethal == 0 ? -30f : 0f;
		return lethal + survival + Math.Min(damage, target.Hp) * 1.3f - retaliation * .48f
			+ target.Attack * .15f + (target.MaxHp - target.Hp) * .09f + _battle.Random.NextSingle() * 3;
	}

	private async Task AiUseCard()
	{
		var playable = _aiDeck.Hand.Where(card => card.CanPlay && AiCardLegal(card) && AiEffectiveCost(card) <= _battle.EnemyActionPoints).ToList();
		if (_battle.IsFinished || playable.Count == 0) return;
		var tactical = _scenario?.RewardSource == "arena";
		var card = tactical ? playable.MaxBy(card => AiCardPriority(card) + _battle.Random.NextSingle())!
			: playable[_battle.Random.Next(playable.Count)];
		if (card.Definition.card_kind == CardDefinition.CardKind.Passive)
		{
			var gateIndex = _battle.NextPassiveGateIndex("ai");
			if (!_battle.TryPlacePassive("ai", gateIndex, card)) return;
			if (!_aiDeck.SetPassive(card)) { _battle.RemovePassive(card); return; }
			_battle.EnemyActionPoints -= AiEffectiveCost(card);
			await OnPassivePlaced(card, _aiDeck, gateIndex);
			return;
		}

		var allies = _enemies.Where(slot => slot.Unit is { Alive: true, CardTargetable: true }).Select(slot => slot.Unit!).ToList();
		var enemies = _allies.Where(slot => slot.Unit is { Alive: true, CardTargetable: true }).Select(slot => slot.Unit!).ToList();
		var source = allies.Count > 0 ? allies[_battle.Random.Next(allies.Count)] : null;
		if (card.Definition.handler_key == "HEAL_PERCENT") source = allies.MinBy(unit => (float)unit.Hp / unit.MaxHp);
		var target = card.Definition.target_kind switch
		{
			CardDefinition.TargetKind.AllyHero => source,
			CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair when enemies.Count > 0 =>
				tactical && card.Definition.handler_key is "DEAL_DAMAGE" or "TRUE_DAMAGE" ? enemies.MinBy(unit => unit.Hp + unit.ShieldPoints)
					: enemies[_battle.Random.Next(enemies.Count)],
			_ => null,
		};
		await ResolveActiveCard(card, source, target, ai: true);
	}

	private int AiCardPriority(CardInstance card) => card.Definition.handler_key switch
	{
		"DEAL_DAMAGE" or "TRUE_DAMAGE" when _allies.Any(slot => slot.Unit is { Alive: true, Hp: <= 28, CardTargetable: true }) => 5,
		"HEAL_PERCENT" or "RECUPERATE" when _enemies.Any(slot => slot.Unit is { Alive: true } unit && unit.Hp * 2 < unit.MaxHp) => 4,
		"HEAL_PERCENT" or "RECUPERATE" when !_enemies.Any(slot => slot.Unit is { Alive: true } unit && unit.Hp < unit.MaxHp) => -3,
		"REVIVE_WITH_PENALTY" when _enemies.Any(slot => slot.Unit is { Alive: true, Hp: <= 25 }) => 4,
		"CANCEL_DAMAGE" or "CANCEL_NEXT_ACTIVE" or "APPLY_SHIELD" => 2,
		_ => 1,
	};
	private int AiEffectiveCost(CardInstance card) => EffectiveCardCost(card, "ai", _battle.EnemyActionPoints);
	private bool AiCardLegal(CardInstance card)
	{
		if (card.Definition.card_kind == CardDefinition.CardKind.Passive) return _battle.NextPassiveGateIndex("ai") >= 0;
		var own = _enemies.Count(slot => slot.Unit?.Alive == true); var opposing = _allies.Count(slot => slot.Unit?.Alive == true);
		return card.Definition.handler_key switch
		{
			"HEAVENLY_REINFORCEMENT" => !_aiDeployedThisTurn && _aiHeroBag.Count > 0 && own < _enemies.Count,
			"BREAKER" => own < opposing,
			"BURN_BOOKS" => _aiDeck.DiscardPile.Count > 0 && opposing > 0,
			"STEAL_DAYLIGHT" => _deck.DiscardPile.Count > 0,
			"UNDERMINE" => _deck.Hand.Count > 0,
			"MEND_BROKEN_MIRROR" => _battle.PlayerUnits.Concat(_battle.EnemyUnits).Any(unit => unit.LinkTurns > 0 || unit.LinkedEnemy >= 0),
			_ => card.Definition.target_kind switch { CardDefinition.TargetKind.AllyHero => own > 0, CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair or CardDefinition.TargetKind.SelectCardsAndEnemies => own > 0 && opposing > 0, _ => true }
		};
	}


	private async Task<bool> TriggerPassive(IEnumerable<UnitSlot> slots, DeckState ownerDeck, string eventKey, PassiveEventContext? context = null)
	{
		var ownerId = ownerDeck.OwnerId;
		var current = context ?? new PassiveEventContext { EventKey = eventKey };
		var previous = _battle.CurrentPassiveEvent;
		_battle.CurrentPassiveEvent = current;
		try
		{
			var cancelled = false;
			foreach (var placed in _battle.MatchingPassives(ownerId, eventKey).ToArray())
			{
				if (!_battle.Passives.Contains(placed) || !PassiveTriggerResolver.CanTrigger(placed, current, _battle)) continue;
				var card = placed.Card;
				if (!PassiveTriggerResolver.StaysInGate(card)) _battle.RemovePassive(card);
				cancelled |= await ResolveTriggeredPassive(ownerDeck, card, current);
				if (cancelled && eventKey is "BEFORE_ATTACK" or "BEFORE_DAMAGE" or "BEFORE_DRAW") break;
			}
			if (eventKey == "PASSIVE_SET" && current.SubjectCard != null && _battle.Passives.Any(placed => placed.Card == current.SubjectCard))
			{
				var expose = ownerDeck.Hand.FirstOrDefault(card => card.Definition.handler_key == "COUNTER_PASSIVE_SET" && card.CanPlay);
				if (expose != null && ownerDeck.SetPassive(expose)) await ResolveTriggeredPassive(ownerDeck, expose, current);
			}
			if (eventKey == "HAND_EMPTY" && ownerDeck.Hand.Count == 0)
			{
				var emergency = ownerDeck.DrawPile.Concat(ownerDeck.DiscardPile).FirstOrDefault(card => card.Definition.handler_key == "EMERGENCY_DRAW" && !card.EmergencyUsed && card.CanPlay);
				if (emergency != null)
				{
					ownerDeck.DrawPile.Remove(emergency);
					ownerDeck.DiscardPile.Remove(emergency);
					emergency.EmergencyUsed = true;
					emergency.FaceUp = true;
					if (_cardResolver.Resolve(CardContext(emergency, ai: ownerId == "ai"), out var error))
					{
						emergency.CooldownRemaining = Param(emergency.Definition, "emergency_cooldown", 3);
						await Announce($"急救「{emergency.Definition.display_name}」自动发动");
					}
					else AddLog($"[color=ff6666]急救Lua错误[/color] {error}");
					ownerDeck.DiscardPlaced(emergency);
				}
			}
			ApplyInvalidatedPassives();
			ApplyPendingSummons();
			_ap = _battle.PlayerActionPoints;
			return cancelled;
		}
		finally { _battle.CurrentPassiveEvent = previous; }
	}

	private async Task<bool> ResolveTriggeredPassive(DeckState ownerDeck, CardInstance card, PassiveEventContext current)
	{
		var ownerId = ownerDeck.OwnerId;
		var handler = card.Definition.handler_key;
		var latchOnly = handler == "MIRROR_ILLUSION" || (handler == "DELAYED_FUSE" && card.RuntimeInts.GetValueOrDefault("latent", 2) > 1);
		if (!latchOnly)
		{
			card.FaceUp = true;
			await AnimateCard(card);
			await Announce($"被动锦囊「{card.Definition.display_name}」发动");
			await ChoosePassiveResponse(ownerDeck, handler, current);
		}
		var exec = CardContext(card, current.SourceUnit, current.SubjectUnit, ai: ownerId == "ai");
		if (!_cardResolver.Resolve(exec, out var error) && error != "CANCELLED") AddLog($"[color=ff6666]被动Lua错误[/color] {error}");
		if (card.RuntimeFlags.Remove("chain_enhanced") && !latchOnly)
			_cardResolver.Resolve(exec, out _);
		if (!latchOnly) await ResolveMirrors(card, ownerId, exec);
		if (!_battle.Passives.Any(item => item.Card == card))
		{
			if (card.IsTemporaryCopy || card.Definition.components.Lifecycle.OnResolve == CardLifecycleComponent.Exile) ownerDeck.Exile(card);
			else { ApplyLeaveCooldown(card); ownerDeck.DiscardPlaced(card); }
		}
		if (!latchOnly) AddLog($"[color=ff99aa]被动锦囊[/color] 「{card.Definition.display_name}」从战门翻面并结算。");
		return exec.Cancelled;
	}

	private async Task ChoosePassiveResponse(DeckState owner, string handler, PassiveEventContext current)
	{
		if (handler == "SOUL_CONTRACT" && owner == _aiDeck && current.SourceUnit is { } attacker)
		{
			var life = (int)Math.Ceiling(attacker.Attack * .5);
			if (attacker.Hp > life)
				current.PayContractWithLife = await AskBattleChoice("灵魂契约", $"支付 {life} 点生命，继续本次攻击？", "支付生命", "取消攻击");
		}
		if (handler == "HARD_CHOICE" && owner == _aiDeck && !_battle.PreventsDiscard("player")
			&& _deck.Hand.Any(card => card != current.SubjectCard))
		{
			current.DiscardForHardChoice = await AskBattleChoice("非暴力不合作", "弃置一张随机手牌，或让我方一名英雄本回合攻击降低。", "弃置手牌", "降低攻击");
		}
		if (handler == "REDIRECT_ATTACK" && owner == _deck)
		{
			var targets = current.AliveAllySlots.Where(index => index != current.AttackTargetSlot).ToArray();
			if (targets.Length == 1) current.RedirectSlot = targets[0];
			else if (targets.Length > 1)
			{
				var dialog = new AcceptDialog { Title = "背刺", DialogText = "选择替代本次攻击目标的友方英雄。", Exclusive = true };
				var choices = new OptionButton();
				foreach (var index in targets) choices.AddItem($"{index + 1} 号位 · {_allies[index].Unit!.Name}");
				dialog.AddChild(choices);
				var choice = new TaskCompletionSource<int>();
				dialog.Confirmed += () => choice.TrySetResult(choices.Selected);
				dialog.Canceled += () => choice.TrySetResult(0);
				AddChild(dialog);
				dialog.PopupCentered();
				current.RedirectSlot = targets[Math.Max(0, await choice.Task)];
				dialog.QueueFree();
			}
		}
	}

	private async Task<bool> AskBattleChoice(string title, string body, string confirm, string cancel)
	{
		var dialog = new ConfirmationDialog { Title = title, DialogText = body, OkButtonText = confirm, CancelButtonText = cancel, Exclusive = true };
		var choice = new TaskCompletionSource<bool>();
		dialog.Confirmed += () => choice.TrySetResult(true);
		dialog.Canceled += () => choice.TrySetResult(false);
		AddChild(dialog);
		dialog.PopupCentered();
		var selected = await choice.Task;
		dialog.QueueFree();
		return selected;
	}
	private async Task ResolveMirrors(CardInstance subject, string subjectOwnerId, CardExecutionContext originalContext)
	{
		if (!ExpansionPassiveEffects.MirrorSafeHandlers.Contains(subject.Definition.handler_key)) return;
		var mirrors = _battle.Passives.Where(p => p.OwnerId != subjectOwnerId && p.Card.Definition.handler_key == "MIRROR_ILLUSION" && p.Card.RuntimeStrings.GetValueOrDefault("mirror_instance") == subject.InstanceId).OrderBy(p => p.SlotIndex).ToList();
		foreach (var placed in mirrors)
		{
			_battle.RemovePassive(placed.Card); var deck = placed.OwnerId == "player" ? _deck : _aiDeck; var opponent = placed.OwnerId == "player" ? _aiDeck : _deck;
			var mirrorContext = new CardExecutionContext { State = _battle, Card = placed.Card, OwnerDeck = deck, OpponentDeck = opponent, Source = originalContext.Target, Target = originalContext.Source, Log = AddLog };
			ExpansionPassiveEffects.Resolve(mirrorContext, subject.Definition.handler_key); placed.Card.FaceUp = true; await AnimateCard(placed.Card); deck.DiscardPlaced(placed.Card); AddLog($"[color=ffcc88]镜像[/color] 「镜花水月」复制了「{subject.Definition.display_name}」的安全原子效果。");
		}
	}
	private async Task CheckEnemyEmptySlots()
	{
		foreach (var slot in _enemies.Where(s => s.Unit?.Alive != true))
			await TriggerPassive(_allies, _deck, "ENEMY_SLOT_EMPTY", new PassiveEventContext { EventKey = "ENEMY_SLOT_EMPTY", SubjectSlotIndex = slot.SlotIndex, SubjectOwnerId = "ai" });
		ApplyPendingSummons();
	}
	private void ApplyPendingSummons()
	{
		foreach (var (ownerId, slotIndex, unit) in _battle.PendingSummons.ToList())
		{
			var row = ownerId == "player" ? _allies : _enemies;
			if (slotIndex >= 0 && slotIndex < row.Count && row[slotIndex].Unit?.Alive != true) { row[slotIndex].SetUnit(unit); AddLog($"[color=ff99aa]召唤[/color] {unit.Name} 出现在{(ownerId == "player" ? "我方" : "敌方")} {slotIndex + 1} 号位。"); }
		}
		_battle.PendingSummons.Clear(); SynchronizeBattleState();
	}
	private void ApplyInvalidatedPassives()
	{
		foreach (var (ownerId, slotIndex, card) in _battle.InvalidatedPassives) { var ownerDeck = ownerId == "player" ? _deck : _aiDeck; if (card.Definition.handler_key == "DYING_WISH") { var exec = CardContext(card, ai: ownerId == "ai"); ExpansionPassiveEffects.Resolve(exec, "DYING_WISH"); card.FaceUp = true; AddLog($"[color=ffcc88]遗愿[/color] 「{card.Definition.display_name}」离开战门前立即结算。"); } ApplyLeaveCooldown(card); ownerDeck.DiscardPlaced(card); AddLog($"[color=ff99aa]反制[/color] 敌方战门中的被动锦囊「{card.Definition.display_name}」被揭穿并失效。"); }
		_battle.InvalidatedPassives.Clear();
	}
	private static void ApplyLeaveCooldown(CardInstance card) { if (card.Definition.effect_params.TryGetValue("cooldown_on_leave", out Variant value) && value.VariantType == Variant.Type.Int) card.CooldownRemaining = value.AsInt32(); }

	private async Task AnimateAttack(UnitSlot a, UnitSlot d) { _status.Text = $"{a.Unit!.Name} 锁定 {d.Unit!.Name}，准备结算……"; AudioManager.Instance?.PlayAttackFor(a.Unit.Type); await Task.WhenAll(a.PlayAttackPose(), d.PlayHitPose()); }
	private async Task Announce(string text) { var label = N<Label>("Announcement"); label.Text = text; label.Visible = true; label.Modulate = new(1.35f, 1.25f, .65f, 0); var t = CreateTween(); t.TweenProperty(label, "modulate:a", 1, .12); t.TweenInterval(.5); t.TweenProperty(label, "modulate:a", 0, .18); await ToSignal(t, Tween.SignalName.Finished); label.Visible = false; }
	private async Task AnimateCard(CardInstance card) { AudioManager.Instance?.PlaySfx(GameSfx.PlayCard); var tile = _cardScene.Instantiate<CardTile>(); AddChild(tile); tile.Setup(card); tile.MouseFilter = MouseFilterEnum.Ignore; var v = GetViewportRect().Size; tile.Size = new(v.X * .12f, v.Y * .28f); tile.Position = new((v.X - tile.Size.X) / 2, v.Y * .32f); tile.Modulate = new(1.5f, 1.5f, 1.5f, 0); tile.Scale = new(.8f, .8f); tile.PivotOffset = tile.Size / 2; var t = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out); t.TweenProperty(tile, "modulate", Colors.White, .18); t.TweenProperty(tile, "scale", Vector2.One, .25); await ToSignal(t, Tween.SignalName.Finished); await ToSignal(GetTree().CreateTimer(.22), SceneTreeTimer.SignalName.Timeout); tile.QueueFree(); }

	private async Task MarkDefeated()
	{
		if (_rules.EnemyRallyShield > 0 && !_battle.RuntimeFlags.Contains("enemy_rallied"))
		{
			var heavy = _enemies.Where(slot => slot.Unit is { CountsForOutcome: true })
				.MaxBy(slot => slot.Unit!.MaxHp);
			if (heavy?.Unit is { Alive: true } boss && boss.Hp * 2 <= boss.MaxHp)
			{
				_battle.RuntimeFlags.Add("enemy_rallied");
				boss.ShieldPoints += _rules.EnemyRallyShield;
				heavy.Refresh();
				AddLog($"[color=ff8877]敌方变化[/color] {boss.Name} 获得 {_rules.EnemyRallyShield} 点护盾。");
			}
		}
		var newlyDead = new List<(UnitState Unit, string Side)>();
		foreach (var s in _allies)
			if (s.Unit is { Alive: false, DeathHandled: false }) { s.Unit.DeathHandled = true; newlyDead.Add((s.Unit!, "player")); }
		foreach (var s in _enemies)
			if (s.Unit is { Alive: false, DeathHandled: false }) { s.Unit.DeathHandled = true; newlyDead.Add((s.Unit!, "ai")); }
		if (newlyDead.Any(item => item.Unit.TriggersHeroDeath)) AudioManager.Instance?.PlaySfx(GameSfx.HeroDies);
		if (newlyDead.Any(item => item.Unit.Definition is HeroDefinition)) _bgm?.TriggerClimax();
		
		foreach (var s in _allies.Concat(_enemies))
			if (s.Unit is { Alive: false }) s.Refresh();
		// 先发布死亡响应；复活与最终防线必须先于胜负判定。
		foreach (var (deadUnit, side) in newlyDead.Where(item => item.Unit.TriggersHeroDeath))
		{
			var ctx = new PassiveEventContext { EventKey = "HERO_DIED", SubjectCard = null, SubjectUnit = deadUnit, SubjectOwnerId = side };
			if (side == "player")
				await TriggerPassive(_allies, _deck, "HERO_DIED", ctx);
			else
				await TriggerPassive(_enemies, _aiDeck, "HERO_DIED", ctx);
		}
		_battle.FinalizeDeaths(
			_allies.Where(slot => slot.Unit != null).Select(slot => slot.Unit!),
			_enemies.Where(slot => slot.Unit != null).Select(slot => slot.Unit!));
		SynchronizeBattleState();
		if (!_battle.IsFinished && newlyDead.Count > 0) await CheckEnemyEmptySlots();
	}

	private void HandleBattleEnd(BattleEventData data)
	{
		if (!_battle.IsFinished) return;
		
		string resultText = _forfeited ? "已认输。本场按失败结算。" : _roundLimitReached ? $"已达到 {_rules.RoundLimit} 回合上限。挑战失败。" : data.Amount switch
		{
			1 => "胜利！所有敌方英雄已被击败。",
			-1 => "失败...我方英雄全部阵亡。",
			_ => "平局！双方英雄同归于尽。"
		};
		if (data.Amount > 0) _bgm?.FadeOutAnd(() => AudioManager.Instance?.PlayVictory());
		else if (data.Amount < 0) _bgm?.FadeOutAnd(() => AudioManager.Instance?.PlayDefeat());
		else AudioManager.Instance?.StopMusic();
		
		AddLog($"[color=ffcc66]战斗结束[/color] {resultText}");
		_status.Text = resultText;
		
		DisableAllBattleControls();
		var elapsed = TimeSpan.FromSeconds(BattleElapsedSeconds);
		var survivors = _allies.Where(slot => slot.Unit is { Alive: true, CountsForOutcome: true })
			.Select(slot => slot.Unit!.Name).ToArray();
		_resultDialog.Title = data.Amount > 0 ? "胜利" : data.Amount < 0 ? "失败" : "平局";
		AcademyArt.BattleButton(_resultDialog.GetOkButton(), data.Amount > 0 ? "victory" : data.Amount < 0 ? "defeat" : "arena");
		var supplies = StoryRun.CurrentStage is { } current
			? PlayerProgress.CompleteBattle("story", current.Id.ToString(), _battle.Outcome, _turn, _runId)
			: _scenario is { RewardSource.Length: > 0 } scenario
				? PlayerProgress.CompleteBattle(scenario.RewardSource, scenario.RewardKey, _battle.Outcome, _turn, _runId)
				: "";
		var story = StoryRun.RecordOutcome(_battle.Outcome, _turn, (long)elapsed.TotalSeconds);
		var reward = StoryRun.IsTraining ? "" : !story.Saved ? "\n故事进度保存失败。" : story.FirstClear
			? $"\n首次通关，获得 {story.PointsAwarded} 点学院功勋。" : "";
		if (story.FirstClear && StoryRun.CurrentStage is { } stage && StoryRun.ChapterFor(stage) is { } chapter && stage.Id == chapter.LastStageId)
			reward += $"\n已完成章节「{chapter.Name}」。";
		if (_scenario?.Report?.Invoke(new(_battle.Outcome, _turn, BattleElapsedSeconds, survivors.Length)) is { Length: > 0 } report)
			reward += $"\n{report}";
		if (supplies.Length > 0) reward += $"\n{supplies}";
		_resultDialog.DialogText = $"{resultText}\n\n第 {_turn} 回合　　用时 {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}\n存活英雄：{(survivors.Length == 0 ? "无" : string.Join("、", survivors))}{reward}";
		_nextStageButton.Visible = story.NextStageId > 0;
		if (GetTree().CurrentScene == this) _resultDialog.CallDeferred(Window.MethodName.PopupCentered);
	}

	private void BuildResultDialog()
	{
		_resultDialog = new AcceptDialog { Name = "BattleResult", Exclusive = true, MinSize = new Vector2I(440, 200), OkButtonText = "再次挑战" };
		AddChild(_resultDialog);
		_resultDialog.Confirmed += ResetTraining;
		_nextStageButton = _resultDialog.AddButton("下一关", true, "next");
		_resultDialog.AddButton(_scenario == null ? "返回关卡" : "返回模式", false, "stages");
		_resultDialog.AddButton("返回主菜单", false, "main");
		_resultDialog.CustomAction += action =>
		{
			_resultDialog.Hide();
			if (action == "next" && StoryRun.CurrentStage is { } stage) StoryRun.SetPreview(stage.Id + 1);
			var destination = action == "main" ? SceneRouter.Scenes.MainMenu : _scenario?.ReturnScene ?? (StoryRun.IsTraining ? SceneRouter.Scenes.ModeSelect : SceneRouter.Scenes.Map);
			BattleScenarioSession.Clear();
			SceneRouter.Instance.ReturnTo(destination);
		};
	}

	private void DisableAllBattleControls()
	{
		N<Button>("HeroBag").Disabled = true;
		_turnControl.SetDisabled(true);
		N<Button>("CatalogButton").Disabled = true;
		foreach (var tile in _hand.GetChildren().OfType<CardTile>())
			tile.MouseFilter = MouseFilterEnum.Ignore;
		foreach (var slot in _allies.Concat(_enemies))
			slot.SetInteractionEnabled(false);
	}

	private void EnableAllBattleControls()
	{
		N<Button>("HeroBag").Disabled = false;
		_turnControl.SetDisabled(false);
		N<Button>("CatalogButton").Disabled = false;
		foreach (var tile in _hand.GetChildren().OfType<CardTile>())
			tile.MouseFilter = MouseFilterEnum.Stop;
		foreach (var slot in _allies.Concat(_enemies))
			slot.SetInteractionEnabled(true);
	}
	private void ApplyLeaderBonus() { if (_leaderId == "hero_role_1") foreach (var s in _allies.Where(s => s.Unit != null)) { s.Unit!.MaxHp += 50; s.Unit.Hp += 50; s.Refresh(); } else if (_leaderId == "hero_role_3") AssignFreeCard(); AddLog("[color=ffee88]队长[/color] 第一名部署英雄成为队长，队长加成开始生效。"); }
	private bool LeaderIsStarTwo() => _allies.Any(s => s.Unit is { Star: >= 2 } u && u.Id == _leaderId);
	private void AssignFreeCard() { _freeCardId = ""; if (((_leaderId == "hero_role_3" && _leaderTurns > 0) || _allies.Any(s => s.Unit is { Id: "hero_role_3", Star: >= 2 })) && _deck.Hand.Count > 0) _freeCardId = _deck.Hand[_battle.Random.Next(_deck.Hand.Count)].Definition.id.ToString(); }
	private int EffectiveCost(CardInstance c) => c.Definition.id.ToString() == _freeCardId ? 0 : EffectiveCardCost(c, "player", _ap);
	private int EffectiveCardCost(CardInstance card, string ownerId, int availableAp)
	{
		var baseCost = card.CurrentCost(availableAp, BattleState.DefaultActionPoints);
		if (card.Definition.card_kind != CardDefinition.CardKind.Active || card.Definition.handler_key == "CHAIN_SCHEME" || card.Definition.cost_mode == "VARIABLE_AP" || baseCost <= 0) return baseCost;
		return Math.Max(0, baseCost - _battle.RuntimeInts.GetValueOrDefault($"chain:{ownerId}"));
	}
	private void ConsumeChainDiscount(string ownerId, CardInstance card)
	{
		var key = $"chain:{ownerId}";
		if (!_battle.RuntimeInts.ContainsKey(key) || card.Definition.card_kind != CardDefinition.CardKind.Active || card.Definition.handler_key == "CHAIN_SCHEME" || card.Definition.cost_mode == "VARIABLE_AP") return;
		var undiscounted = card.CurrentCost(ownerId == "player" ? _ap : _battle.EnemyActionPoints, BattleState.DefaultActionPoints);
		if (undiscounted <= 0) { (ownerId == "player" ? _deck : _aiDeck).Draw(1); }
		_battle.RuntimeInts.Remove(key); _battle.RuntimeInts.Remove($"chain_keep:{ownerId}");
	}
	internal static int CalculateNextTurnActionPoints(bool forcedZero, int? actionPointsOverride, int bonus, int baseline = BattleState.DefaultActionPoints) => Math.Max(0, forcedZero ? 0 : (actionPointsOverride ?? baseline) + bonus);
	private void OpenSkillDialog()
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped) return;
		if (_allyIndex < 0 || _allies[_allyIndex].Unit == null) { _status.Text = "请先选择我方英雄"; return; }
		var u = _allies[_allyIndex].Unit!; if (u.Cooldown > 0) { _status.Text = $"技能冷却剩余 {u.Cooldown} 回合"; return; }
		var list = N<VBoxContainer>("SkillList"); Clear(list); var d = (HeroDefinition)u.Definition; var texts = new List<string> { d.skill_1_text }; if (!string.IsNullOrEmpty(d.skill_2_text)) texts.Add(d.skill_2_text); for (var i = 0; i < texts.Count; i++) { var index = i; var b = new Button { Text = $"技能 {i + 1}\n{texts[i]}", SizeFlagsVertical = SizeFlags.ExpandFill }; b.Pressed += () => ExecuteSkill(index); list.AddChild(b); }
		N<AcceptDialog>("SkillDialog").PopupCenteredRatio(.58f);
	}
	private void ContextSkillRequested(UnitSlot slot)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || slot.Unit?.Alive != true || slot.Side != "ally") return;
		var currentTarget = _allyIndex == slot.SlotIndex ? _enemyIndex : -1;
		_allyIndex = slot.SlotIndex;
		_enemyIndex = currentTarget;
		RefreshSelection();
		OpenSkillDialog();
	}
	public void ExecuteSkill(int skill)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || _allyIndex < 0 || _allies[_allyIndex].Unit is not { Alive: true, Cooldown: <= 0, CeasefireTurns: <= 0 }) return;
		var u = _allies[_allyIndex].Unit!; var id = u.Id; if (id == "hero_role_4" && (_enemyIndex < 0 || _enemies[_enemyIndex].Unit == null)) { N<AcceptDialog>("SkillDialog").Hide(); _status.Text = "祭司技能需要先选择敌方目标"; return; }
		if (id == "hero_role_1") u.TauntTurns = u.Star >= 5 ? 3 : 2; else if (id == "hero_role_2") u.SkillTurns = 2; else if (id == "hero_role_3") { var count = Math.Min(2, _aiDeck.Hand.Count); for (var i = 0; i < count; i++) _aiDeck.Discard(_aiDeck.Hand[0]); _ap = 0; } else if (id == "hero_role_4") { var target = _enemies[_enemyIndex].Unit!; if (skill == 0) { var down = Math.Min(2, target.Attack); target.Attack -= down; target.AttackRestore += down; target.DebuffTurns = 3; } else { u.LinkedEnemy = _enemyIndex; u.LinkTurns = 2; } u.Hp = Math.Min(u.MaxHp, u.Hp + Mathf.RoundToInt(u.Hp * (u.Star >= 5 ? .1f : .05f))); }
		var d = (HeroDefinition)u.Definition; u.Cooldown = Math.Max(0, d.skill_cooldown - (u.Star >= 2 && id == "hero_role_4" ? 1 : 0) - (_leaderId == "hero_role_4" && _leaderTurns > 0 ? 1 : 0)); AddLog($"[color=99ddff]技能[/color] {u.Name} 使用技能 {skill + 1}。"); N<AcceptDialog>("SkillDialog").Hide(); RefreshAll();
		_ = _allies[_allyIndex].PlaySkillPose();
	}

	private static void TickGrudge(IEnumerable<UnitSlot> slots) { foreach (var unit in slots.Where(slot => slot.Unit != null).Select(slot => slot.Unit!)) { if (unit.GrudgeStacks <= 0) continue; unit.GrudgeStacks--; unit.Attack += unit.GrudgeAttackPenaltyPerStack; if (unit.GrudgeStacks == 0) unit.GrudgeAttackPenaltyPerStack = 0; } }
	private void TickStatuses() { if (_leaderTurns > 0) _leaderTurns--; foreach (var s in _allies.Where(s => s.Unit != null)) { var u = s.Unit!; u.Cooldown = Math.Max(0, u.Cooldown - 1); u.SkillTurns = Math.Max(0, u.SkillTurns - 1); u.TauntTurns = Math.Max(0, u.TauntTurns - 1); u.CeasefireTurns = Math.Max(0, u.CeasefireTurns - 1); if (u.LinkTurns > 0) { if (u.LinkedEnemy >= 0 && _enemies[u.LinkedEnemy].Unit != null) { u.Attack = Math.Max(0, u.Attack - 1); _enemies[u.LinkedEnemy].Unit!.Attack = Math.Max(0, _enemies[u.LinkedEnemy].Unit!.Attack - 1); } u.LinkTurns--; } } foreach (var s in _enemies.Where(s => s.Unit != null)) { var u = s.Unit!; u.CeasefireTurns = Math.Max(0, u.CeasefireTurns - 1); if (u.DebuffTurns > 0 && --u.DebuffTurns == 0) { u.Attack += u.AttackRestore; u.AttackRestore = 0; } } }
	private async Task TickOwnerStartStatuses(string ownerId)
	{
		var row = ownerId == "player" ? _allies : _enemies;
		var fatigue = _rules.FatigueFromRound > 0 && _turn >= _rules.FatigueFromRound ? (_turn - _rules.FatigueFromRound + 1) * 3 : 0;
		if (fatigue > 0)
			AddLog($"[color=ffcc66]竞技疲劳[/color] {(ownerId == "player" ? "我方" : "敌方")}所有英雄受到 {fatigue} 点穿盾伤害。");
		foreach (var slot in row.Where(s => s.Unit?.Alive == true))
		{
			var unit = slot.Unit!; var marks = unit.RuntimeInts.GetValueOrDefault("flame_marks");
			if (marks > 0) DamageResolution.Apply(new(null, unit, null, marks * 3, "STATUS"), marks * 3);
			if (fatigue > 0 && unit.Alive && unit.CountsForOutcome)
				DamageResolution.Apply(new(null, unit, null, fatigue, "FATIGUE", BypassShield: true), fatigue);
			if (unit.RuntimeInts.TryGetValue("cicada_rounds", out var rounds) && rounds > 0 && --rounds == 0) { unit.RuntimeInts.Remove("cicada_rounds"); unit.RuntimeInts.Remove("cicada_heal_pct"); } else if (rounds > 0) unit.RuntimeInts["cicada_rounds"] = rounds;
		}
		await MarkDefeated();
	}
	private void TickOwnerEndStatuses(string ownerId)
	{
		var chainKey = $"chain:{ownerId}"; var keepKey = $"chain_keep:{ownerId}";
		if (_battle.RuntimeInts.ContainsKey(chainKey))
		{
			var keep = _battle.RuntimeInts.GetValueOrDefault(keepKey);
			if (keep > 0) _battle.RuntimeInts[keepKey] = keep - 1;
			else { _battle.RuntimeInts.Remove(chainKey); _battle.RuntimeInts.Remove(keepKey); }
		}
		var row = ownerId == "player" ? _allies : _enemies;
		foreach (var slot in row.Where(s => s.Unit != null).ToList())
		{
			var unit = slot.Unit!;
			if (unit.RuntimeInts.Remove("coercion_attack_loss", out var loss)) unit.Attack += loss;
			if (unit.RuntimeFlags.Remove("rest_no_attack")) unit.CanAttack = true;
			if (unit.RuntimeFlags.Remove("stealth")) { unit.Attack = Math.Max(0, unit.Attack - unit.RuntimeInts.GetValueOrDefault("stealth_bonus")); unit.RuntimeInts.Remove("stealth_bonus"); }
			if (unit.RuntimeInts.TryGetValue("charge_stacks", out var charge) && --charge <= 0) { unit.RuntimeInts.Remove("charge_stacks"); unit.Attack = Math.Max(0, unit.Attack - unit.RuntimeInts.GetValueOrDefault("charge_bonus")); unit.RuntimeInts.Remove("charge_bonus"); unit.ExtraAttacksRemaining++; } else if (charge > 0) unit.RuntimeInts["charge_stacks"] = charge;
			if (unit.RuntimeInts.TryGetValue("breaker_bonus", out var breaker) && unit.RuntimeInts.GetValueOrDefault("breaker_rounds") <= 0) { unit.Attack = Math.Max(0, unit.Attack - breaker); unit.RuntimeInts.Remove("breaker_bonus"); unit.RuntimeInts.Remove("breaker_rounds"); } else if (unit.RuntimeInts.TryGetValue("breaker_rounds", out var breakerRounds) && --breakerRounds <= 0) { unit.Attack = Math.Max(0, unit.Attack - breaker); unit.RuntimeInts.Remove("breaker_bonus"); unit.RuntimeInts.Remove("breaker_rounds"); } else if (breakerRounds > 0) unit.RuntimeInts["breaker_rounds"] = breakerRounds;
			if (unit.RuntimeInts.TryGetValue("final_defense_turns", out var finalTurns) && --finalTurns <= 0) { unit.Attack = Math.Max(0, unit.Attack - unit.RuntimeInts.GetValueOrDefault("final_defense_bonus")); unit.RuntimeInts.Remove("final_defense_bonus"); unit.RuntimeInts.Remove("final_defense_turns"); unit.RuntimeFlags.Remove("retaliation_immune"); } else if (finalTurns > 0) unit.RuntimeInts["final_defense_turns"] = finalTurns;
			if (unit.RuntimeInts.TryGetValue("temporary_rounds", out var temporary) && --temporary <= 0) { var releaseStar = unit.RuntimeInts.GetValueOrDefault("temporary_release_star"); if (releaseStar >= 4) { unit.Star = releaseStar >= 5 ? 1 : 0; unit.RuntimeInts.Remove("temporary_rounds"); unit.RuntimeInts.Remove("temporary_release_star"); } else { slot.SetUnit(null); _battle.SetSlotUnit(ownerId, slot.SlotIndex, null); } } else if (temporary > 0) unit.RuntimeInts["temporary_rounds"] = temporary;
		}
		SynchronizeBattleState();
	}
	public void RefreshAll()
	{
		_apMaximum = Math.Max(_apMaximum, _ap);
		if (_allies.Count(s => s.Unit is { Alive: true }) + _enemies.Count(s => s.Unit is { Alive: true }) >= 10) _bgm?.ActivateLayer();
		_turnControl.SetActionPoints(_ap, _apMaximum, _ap <= 0 || !HasObviousLegalAction());
		UpdatePile("HeroBag", "英雄牌库", _heroBag.Count);
		UpdatePile("DrawPile", "抽牌堆", _deck.DrawPile.Count);
		UpdatePile("DiscardPile", "弃牌堆", _deck.DiscardPile.Count);
		UpdatePile("CatalogButton", "本场锦囊总览", ResolveSelectedDeck().Count);
		N<Button>("EndTurnButton").TooltipText = RequiresHeroDeployment() ? "本回合必须先部署一名英雄" : "结束当前回合";
		_passiveGate.SetCards(_battle.Passives);
		Clear(_hand); foreach (var card in _deck.Hand) { var tile = _cardScene.Instantiate<CardTile>(); _hand.AddChild(tile); tile.Setup(card); tile.CardChosen += ChooseCard; _hand.RegisterCard(tile); }
		_hand.CallDeferred(HandFan.MethodName.ArrangeCards, false); RefreshEnemyHand(); RefreshSelection(); if (_battle.IsFinished) DisableAllBattleControls();
	}
	private void UpdatePile(string node, string label, int count)
	{
		var button = N<Button>(node);
		button.Text = count.ToString();
		button.TooltipText = $"{label} · {count}";
	}
	private bool HasObviousLegalAction()
	{
		if (_battle.IsFinished) return false;
		if (!_playerDeployedThisTurn && _heroBag.Count > 0 && _allies.Any(slot => slot.Unit?.Alive != true)) return true;
		if (_ap <= 0) return false;
		if (_allies.Any(slot => slot.Unit is { Alive: true, HasAttackedThisTurn: false }) && _enemies.Any(slot => slot.Unit?.Alive == true)) return true;
		if (_deck.Hand.Any(card => EffectiveCost(card) <= _ap)) return true;
		return _allies.Any(slot => slot.Unit is { Alive: true, Cooldown: <= 0 });
	}
	private void RefreshEnemyHand() { var row = N<HBoxContainer>("EnemyHand"); Clear(row); foreach (var card in _aiDeck.Hand) { var tile = _cardScene.Instantiate<CardTile>(); row.AddChild(tile); tile.Setup(card, true, true); tile.CustomMinimumSize = new(20, 32); tile.MouseFilter = MouseFilterEnum.Ignore; } }
	private static void Clear(Node node) { foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); } }
	private void RefreshSelection() { for (var i = 0; i < _allies.Count; i++) { _allies[i].SetSelected(i == _allyIndex); _allies[i].SetPlacementHint(_pendingHero != null && !_playerDeployedThisTurn); } for (var i = 0; i < _enemies.Count; i++) _enemies[i].SetSelected(i == _enemyIndex); }
	private void ShowPile(string title, IEnumerable<CardInstance> cards) { PopulatePile(title, cards.ToList()); N<AcceptDialog>("PileDialog").PopupCenteredRatio(.65f); }
	private void ShowCatalog() { PopulatePile("本场锦囊牌组", ResolveSelectedDeck().Select(c => new CardInstance(c, "catalog")).ToList()); N<AcceptDialog>("PileDialog").PopupCenteredRatio(.72f); }
	private void PopulatePile(string title, List<CardInstance> cards) { var dialog = N<AcceptDialog>("PileDialog"); dialog.Title = $"{title}（{cards.Count}）"; var grid = N<GridContainer>("PileCards"); Clear(grid); foreach (var c in cards) { var tile = _cardScene.Instantiate<CardTile>(); grid.AddChild(tile); tile.Setup(c); tile.CustomMinimumSize = CardTile.NativeSize; tile.CardChosen += ShowCardDetail; } }
	private void ShowCardDetail(CardInstance card) { var pile = N<AcceptDialog>("PileDialog"); if (pile.Visible) pile.Hide(); _rightSidebar.ShowCard(card); }
	private void ShowUnitDetail(UnitSlot slot) { if (slot.Unit != null) _rightSidebar.ShowUnit(slot.Unit, slot.Side == "enemy"); }
	private async void OnCardDropped(UnitSlot slot, CardInstance card)
	{
		if (BattleInputLocked || !_deck.Hand.Contains(card)) return;
		var target = card.Definition.target_kind;
		var validSide = slot.Side == "enemy"
			? target is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AnyUnit or CardDefinition.TargetKind.AllyEnemyPair
			: target is not CardDefinition.TargetKind.Enemy and not CardDefinition.TargetKind.None;
		if (!validSide) { _status.Text = "该位置不是此锦囊的合法目标"; return; }
		ChooseCard(card);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		slot.Activate();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (_pendingCard == card && _pendingCardTarget == slot.SlotIndex) slot.Activate();
	}
	private void AddLog(string e) { _logs.Insert(0, $"[b]第 {_turn} 回合[/b]　{e}"); if (_logs.Count > 80) _logs.RemoveAt(_logs.Count - 1); N<RichTextLabel>("LogText").Text = string.Join("\n\n", _logs); }
	public void ReloadCardScripts()
	{
		// 传递所有卡牌定义给 Reload，使其在替换前验证所有脚本。
		_cardResolver.ReloadLua(content.cards);
		var errors = new List<string>(); foreach (var card in content.cards) if (!_cardResolver.ValidateLua(card.lua_script, out var error)) errors.Add($"{card.display_name}：{error}");
		if (errors.Count == 0) { _status.Text = $"{CardCatalog.V2ExpectedCount}张卡牌Lua脚本已重新加载并通过校验"; AddLog($"[color=77ee99]Lua热重载[/color] {CardCatalog.V2ExpectedCount}张卡牌脚本校验通过。"); }
		else { _status.Text = $"Lua热重载失败：{errors.Count}张脚本错误"; AddLog($"[color=ff6666]Lua热重载失败[/color]\n{string.Join("\n", errors)}"); }
	}
	private static string HeroIdentity(HeroDefinition h) => h.display_name.Trim() == h.character_number.ToString() ? h.character_number.ToString() : $"{h.character_number} · {h.display_name}";
	private void TestModeToggled(bool enabled) { N<Button>("OpenTestEditor").Disabled = !enabled; _status.Text = enabled ? "测试模式已开启：可修改本次运行数值" : "正常模式"; }
	private void OpenTestEditor() { if (!N<CheckButton>("TestMode").ButtonPressed) return; var c = N<OptionButton>("Category"); c.Clear(); foreach (var s in new[] { "我方场上英雄", "敌方场上英雄", "英雄资源", "锦囊资源", "怪物资源" }) c.AddItem(s); LoadTestCategory(0); N<AcceptDialog>("TestEditorDialog").PopupCenteredRatio(.58f); }
	private void LoadTestCategory(int category) { _testTargets.Clear(); var target = N<OptionButton>("Target"); target.Clear(); if (category is 0 or 1) { var slots = category == 0 ? _allies : _enemies; foreach (var s in slots.Where(s => s.Unit != null)) AddTest($"{s.SlotIndex + 1}号位：{s.Unit!.Name}", "unit", s.Unit, s); } else if (category == 2) foreach (var h in content.heroes) AddTest(HeroEditorIdentity(h), "hero", h); else if (category == 3) foreach (var c in content.cards) AddTest(c.display_name, "card", c); else foreach (var m in content.monsters) AddTest(m.display_name, "monster", m); if (_testTargets.Count > 0) LoadTestTarget(0); }
	private void AddTest(string label, string kind, object target, UnitSlot? slot = null) { N<OptionButton>("Target").AddItem(label); _testTargets.Add((kind, target, slot)); }
	private static string HeroEditorIdentity(HeroDefinition hero)
	{
		var identity = HeroIdentity(hero);
		return identity.EndsWith(hero.TypeName(), StringComparison.Ordinal) ? identity : $"{identity} · {hero.TypeName()}";
	}
	private void LoadTestTarget(int i) { if (i < 0 || i >= _testTargets.Count) return; var e = _testTargets[i]; var unit = e.Target as UnitState; var hero = e.Target as HeroDefinition; var monster = e.Target as MonsterDefinition; var card = e.Target as CardDefinition; SetTest("Hp", unit != null); SetTest("MaxHp", unit != null || hero != null || monster != null); SetTest("Attack", unit != null || hero != null || monster != null); SetTest("Exp", unit != null); SetTest("Cost", card != null); SetTest("Effect", card != null); N<SpinBox>("TestHp").Value = unit?.Hp ?? 0; N<SpinBox>("TestMaxHp").Value = unit?.MaxHp ?? hero?.max_hp ?? monster?.max_hp ?? 0; N<SpinBox>("TestAttack").Value = unit?.Attack ?? hero?.attack ?? monster?.attack ?? 0; N<SpinBox>("TestExp").Value = unit?.Exp ?? 0; N<SpinBox>("TestCost").Value = card?.action_cost ?? 0; N<SpinBox>("TestEffect").Value = card?.effect_amount ?? 0; }
	private void SetTest(string name, bool visible) { N<Control>(name + "Label").Visible = visible; N<Control>("Test" + name).Visible = visible; }
	private void ApplyTestValues() { if (_testTargets.Count == 0) return; var e = _testTargets[N<OptionButton>("Target").Selected]; if (e.Target is UnitState u) { u.MaxHp = Math.Max(1, (int)N<SpinBox>("TestMaxHp").Value); u.Hp = Math.Clamp((int)N<SpinBox>("TestHp").Value, 0, u.MaxHp); u.Attack = Math.Max(0, (int)N<SpinBox>("TestAttack").Value); u.Exp = Math.Max(0, (int)N<SpinBox>("TestExp").Value); e.Slot?.Refresh(); } else if (e.Target is HeroDefinition h) { h.max_hp = Math.Max(1, (int)N<SpinBox>("TestMaxHp").Value); h.attack = Math.Max(0, (int)N<SpinBox>("TestAttack").Value); } else if (e.Target is MonsterDefinition m) { m.max_hp = Math.Max(1, (int)N<SpinBox>("TestMaxHp").Value); m.attack = Math.Max(0, (int)N<SpinBox>("TestAttack").Value); } else if (e.Target is CardDefinition c) { c.action_cost = Math.Max(0, (int)N<SpinBox>("TestCost").Value); c.effect_amount = (int)N<SpinBox>("TestEffect").Value; } RefreshAll(); }
}
