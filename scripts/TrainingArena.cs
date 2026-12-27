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
	private BattleDecoration _stage = null!;
	private bool _draggingHero;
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
	private int _playerApPeak = BattleState.DefaultActionPoints, _aiApPeak = BattleState.DefaultActionPoints;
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
		_rightSidebar.EffectiveCost = EffectiveCost;
		var fxLayer = N<Control>("Battlefield").GetNode<Control>("BattleFxLayer");
		_cardNotices = fxLayer.GetNodeOrNull<BattleFeedback>("BattleFeedback") ?? BattleFeedback.Attach(fxLayer);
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
		_stage.Open();
		if (DisplayServer.GetName() != "headless") { AudioManager.Instance?.StopMusic(); AudioManager.Instance?.PlaySfx(GameSfx.Horn); _bgm.Start(); PlayShuffleAfterTransition(); }
	}
	private void ApplyBattleVisuals()
	{
		TextureFilter = TextureFilterEnum.Nearest;
		var background = AcademyArt.Background(AcademyArt.Encounter());
		var layer = GetNode<Control>("BackgroundLayer");
		layer.AddChild(background);
		_stage = new BattleDecoration();
		layer.AddChild(_stage);
		_stage.Setup(N<Control>("Battlefield"), GetNode<Control>("Margin"), background, _hand);
		foreach (var path in new[] { "CenterColumn/Battlefield", "CenterColumn/HandArea", "RightSidebar" })
			GetNode<PanelContainer>("Margin/Root/MainRow/" + path).AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
		SetupBattleHud();
		BattleDecoration.ButtonStyle(N<Button>("DrawPile"), "draw");
		BattleDecoration.ButtonStyle(N<Button>("DiscardPile"), "discard");
		BattleDecoration.ButtonStyle(N<Button>("CatalogButton"), "deck");
		foreach (var dialog in GetChildren().OfType<AcceptDialog>())
			AcademyStyle.Dialog(dialog);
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
	public override void _Input(InputEvent input)
	{
		if (input is InputEventMouseButton { Pressed: true } or InputEventKey { Pressed: true })
			_stage?.Skip();
		if (input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Tab or Key.Escape,
			AltPressed: false, CtrlPressed: false, MetaPressed: false } key || !IsNodeReady()
			|| _passiveGate.Expanded || GetChildren().OfType<Window>().Any(window => window.Visible)) return;
		if (key.Keycode == Key.Tab) _battleInfo.ButtonPressed = !_battleInfo.ButtonPressed;
		else
		{
			// 点选卡牌后焦点仍在按钮上，在按钮消耗 Esc 前先取消当前操作。
			if (BattleInputLocked || GetViewport().GuiIsDragging()) return;
			if (_bookmark.Expanded) _bookmark.Collapse();
			else if (_pendingHero != null || _pendingCard != null || _allyIndex >= 0 || _enemyIndex >= 0) CancelSelection();
			else if (_rightSidebar.ShowingDetail) _rightSidebar.ShowCommanderOverview();
			else return;
		}
		GetViewport().SetInputAsHandled();
	}

	public override void _Notification(int what)
	{
		if (!IsNodeReady()) return;
		if (what == NotificationDragBegin)
		{
			var data = GetViewport().GuiGetDragData();
			var source = data.VariantType == Variant.Type.Int && GodotObject.IsInstanceIdValid(data.AsUInt64())
				? GodotObject.InstanceFromId(data.AsUInt64()) : null;
			_draggingHero = source is HeroReserveButton;
			_draggingTargetCard = source is CardTile { Card: { } card } && RequiresUnitTarget(card.Definition);
			if (!_draggingHero && _pendingHero != null) CancelSelection(false);
			RefreshBattleInfo();
		}
		else if (what == NotificationDragEnd && _draggingTargetCard)
		{
			_draggingTargetCard = false;
			RefreshBattleInfo();
		}
		else if (what == NotificationDragEnd && _draggingHero)
		{
			_draggingHero = false;
			if (_pendingHero != null) CancelSelection();
			RefreshHeroList();
		}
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
		RefreshBattleInfo();
		_battle.PlayerActionPoints = _ap;
		_turnControl.SetDisabled(true);
		N<Button>("HeroBag").Disabled = true;
		RefreshHeroList();
		N<Button>("SettingsButton").Disabled = true;
		try { await action(); }
		finally
		{
			_resolvingAction = false;
			if (IsInsideTree())
			{
				RefreshBattleInfo();
				RefreshHeroList();
				N<Button>("SettingsButton").Disabled = false;
				if (!_battle.IsFinished)
				{
					_turnControl.SetDisabled(false);
					N<Button>("HeroBag").Disabled = false;
				}
			}
		}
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
		_cardNotices.Clear();
		_immediateResponses.Clear();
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
		_playerApPeak = _ap;
		_aiApPeak = _rules.EnemyStartingAp;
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
		BattleHint = "展开左侧「待命英雄」，拖动或点选英雄部署";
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
		_banner.SetRound(BattleTitle, $"{_turn:00}{limit}");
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
			AcademyStyle.Dialog(confirm, destructive: true);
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
		_playerApPeak = _apMaximum;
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
			_battle.RestorePassive(passive.OwnerId, passive.SlotIndex, card);
		}
		_battle.SetReserveHeroCount("player", _heroBag.Count);
		_battle.SetReserveHeroCount("ai", _aiHeroBag.Count);
		RefreshBattleTitle();
		SynchronizeBattleState();
		CancelSelection(false);
		BattleHint = "对局存档已读取";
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
	private CardExecutionContext CardContext(CardInstance card, UnitState? source = null, UnitState? target = null, bool ai = false, bool sync = true)
	{
		if (sync) SynchronizeBattleState();
		var owner = ai ? _aiDeck : _deck;
		return new()
		{
			State = _battle, Card = card, OwnerDeck = owner, OpponentDeck = ai ? _deck : _aiDeck,
			Source = source, Target = target, Log = AddLog,
			Selection = !ai && _cardSelection?.CardInstanceId == card.InstanceId ? _cardSelection : null,
			DeployReserveHero = star => DeployReserveHeroFromCard(star, ai),
			DrawHandler = count => DrawWithResponses(owner, count), DamageHandler = ApplyCardDamage,
		};
	}
	private static UnitState FromMonster(MonsterDefinition d) => new() { Definition = d, Name = d.display_name, Type = d.TypeName(), Hp = d.max_hp, MaxHp = d.max_hp, Attack = d.attack, Star = 1, RetaliationRatio = d.retaliation_ratio };
	private void OpenHeroBag()
	{
		if (BattleInputLocked) return;
		if (_pendingHero != null) { CancelSelection(); return; }
		if (!RequiresHeroDeployment()) { BattleHint = _playerDeployedThisTurn ? "本回合已部署英雄" : "暂无可部署的英雄或空位"; return; }
		_bookmark.Open();
	}

	private void RefreshHeroList()
	{
		var list = N<GridContainer>("HeroList");
		// Reserve room for the floating controls only when the enemy row is crowded.
		bool crowded = _enemies.Count(slot => slot.Unit?.Alive == true) > 1;
		var frame = N<MarginContainer>("EnemyFrame");
		var inset = crowded ? 206 : 0;
		if (frame.GetThemeConstant("margin_left") != inset)
		{
			frame.AddThemeConstantOverride("margin_left", inset);
			frame.AddThemeConstantOverride("margin_right", inset);
		}
		RefreshBookmark();
		// Let Godot finish dispatching the drop before rebuilding its source list.
		if (_draggingHero) return;
		if (!list.GetChildren().OfType<HeroReserveButton>().Select(b => b.Hero).SequenceEqual(_heroBag))
		{
			Clear(list);
			foreach (var hero in _heroBag)
			{
				var button = new HeroReserveButton();
				button.Setup(hero, candidate => { SelectHero(candidate); return _pendingHero == candidate && !BattleInputLocked; });
				list.AddChild(button);
			}
		}
		var available = RequiresHeroDeployment() && !BattleInputLocked;
		foreach (var button in list.GetChildren().OfType<HeroReserveButton>())
		{
			var state = button.Hero.State;
			button.Disabled = !available;
			var boost = state.RuntimeStrings.GetValueOrDefault("academy_research");
			button.TooltipText = $"{state.Name} · {state.Type}　HP {state.MaxHp}　攻击 {state.Attack}\n{button.Hero.Definition.description}"
				+ (boost == null ? "" : $"\n研发 {boost}") + (available ? "\n拖入我方分镜，或点选后选择站位" : "");
		}
	}

	public void SelectHero(HeroCardInstance hero)
	{
		if (BattleInputLocked || !_heroBag.Contains(hero)) return;
		if (!RequiresHeroDeployment()) { BattleHint = _playerDeployedThisTurn ? "本回合已部署英雄" : "我方已满员"; return; }
		CancelSelection(false);
		_pendingHero = hero;
		BattleHint = $"部署 {hero.State.Name}　·　选择空位　　Esc 取消";
		RefreshSelection();
	}
	// Leader health applies immediately, including to the first hero herself.
	private int DeploymentHpBonus(HeroCardInstance hero) =>
		_leaderId == "" ? (hero.Definition.id == "hero_role_1" ? GuardHpBonus : 0)
		: _leaderId == "hero_role_1" && (_leaderTurns > 0 || LeaderIsStarTwo()) ? GuardHpBonus : 0;
	private const int GuardHpBonus = 50;

	private async void AllyChosen(UnitSlot slot)
	{
		if (BattleInputLocked) return;
		if (_pendingHero is { } hero)
		{
			if (_playerDeployedThisTurn) { BattleHint = "本回合已经部署过英雄"; return; }
			if (slot.Unit?.Alive == true) { BattleHint = "该站位已有存活英雄"; return; }
			slot.SetUnit(hero.Deploy());
			_battle.SetSlotUnit("player", slot.SlotIndex, slot.Unit);
			_heroBag.Remove(hero);
			_battle.DecrementReserveHero("player");
			_playerDeployedThisTurn = true;
			if (_leaderId == "")
			{
				_leaderId = hero.Definition.id.ToString();
				_leaderTurns = hero.Definition.CustomValue("leader_duration", 0).AsInt32();
				ApplyLeaderBonus();
			}
			else
			{
				var hpBonus = DeploymentHpBonus(hero);
				slot.Unit!.MaxHp += hpBonus;
				slot.Unit.Hp += hpBonus;
			}
			AddLog($"[color=75d7ff]免费部署[/color] {hero.Definition.display_name} 进入我方 {slot.SlotIndex + 1} 号位（本回合部署次数已用）。");
			_pendingHero = null;
			_allyIndex = -1;
			BattleHint = $"{hero.Definition.display_name} 已部署至 {slot.SlotIndex + 1} 号位";
			// Refresh leader-adjusted HP before folding the detail panel away.
			_rightSidebar.ShowUnit(slot.Unit!, false);
			_rightSidebar.ShowCommanderOverview();
			RefreshAll();
			AudioManager.Instance?.PlaySfx(GameSfx.Advance);
			_cardNotices.Play(slot, BattleFeedback.Kind.Deploy, "登场");
			await PresentPose(slot.PlayDeployAnimation());
			return;
		}
		if (slot.Unit?.Alive != true) return;
		if (_pendingCard == null) ShowUnitDetail(slot);
		else if (!RequiresUnitTarget(_pendingCard.Definition) || _cardSelection?.Phase == "TARGETS" ||
			(_pendingCard.Definition.target_kind == CardDefinition.TargetKind.Enemy && !NeedsSource(_pendingCard.Definition)) ||
			!CardApi.Eligible(slot.Unit)) return;
		if (_pendingCard == null && _allyIndex == slot.SlotIndex && _enemyIndex < 0) return;
		_allyIndex = slot.SlotIndex; _enemyIndex = -1;
		if (_pendingCard is { } card)
		{
			if (card.Definition.target_kind != CardDefinition.TargetKind.AllyEnemyPair && _pendingCardTarget == slot.SlotIndex)
				await RunBattleAction(() => UseCard(slot));
			else PreviewCard(slot);
		}
		else BattleHint = $"已选择 {slot.Unit.Name}；请选择敌方目标";
		RefreshSelection();
	}
	private async void EnemyChosen(UnitSlot slot)
	{
		if (BattleInputLocked || slot.Unit?.Alive != true) return;
		if (_pendingCard == null && _pendingHero == null) ShowUnitDetail(slot);
		if (_pendingCard != null)
		{
			if (_playerBattlePhaseSkipped) return;
			if (!slot.Unit.CardTargetable) { BattleHint = "该召唤物不能成为锦囊目标"; return; }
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
				else BattleHint = $"继续选择目标（{count}/{total}）";
				return;
			}
			if (_pendingCard.Definition.target_kind is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair)
			{
				if (NeedsSource(_pendingCard.Definition) && (_allyIndex < 0 || _allies[_allyIndex].Unit?.Alive != true)) { BattleHint = "请先选择我方英雄"; return; }
				if (_enemyIndex == slot.SlotIndex) await RunBattleAction(() => UseEnemyCard(slot));
				else PreviewEnemyCard(slot);
			}
			return;
		}
		if (_allyIndex < 0 || _allies[_allyIndex].Unit?.Alive != true) { BattleHint = "已查看敌方英雄。先选择我方英雄，再选择攻击目标。"; return; }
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
		BattleHint = $"{BattleRules.GetRelation(a.Type, d.Type)}：伤害 {damage}，反伤 {counter}；再次点击目标结算";
	}

	public Task ConfirmAttack() => RunBattleAction(async () =>
	{
		if (_playerBattlePhaseSkipped) return;
		if (_allyIndex < 0 || _enemyIndex < 0) return;
		if (_ap <= 0) { BattleHint = "普通攻击需要 1 点行动点"; return; }
		var attacker = _allies[_allyIndex];
		var defender = _enemies[_enemyIndex];
		if (!CanAttack(attacker.Unit) || defender.Unit?.Alive != true) { BattleHint = "该英雄本回合无法再次攻击"; return; }
		var landed = await ResolveAttack(attacker, defender, ai: false);
		CancelSelection(false);
		if (!_battle.IsFinished) BattleHint = landed ? "攻击结算完成" : "此次攻击被阻止";
		RefreshAll();
	});

	private async Task<bool> ResolveAttack(UnitSlot attackerSlot, UnitSlot defenderSlot, bool ai, bool free = false)
	{
		var attacker = attackerSlot.Unit!;
		var defender = defenderSlot.Unit!;
		var defenders = ai ? _allies : _enemies;
		var attackers = ai ? _enemies : _allies;
		var defenseDeck = ai ? _deck : _aiDeck;
		var attackDeck = ai ? _aiDeck : _deck;
		var stealth = attacker.RuntimeFlags.Contains("stealth");
		var priorAp = ai ? _battle.EnemyActionPoints : _ap;
		if (!free)
		{
			if (attacker.HasAttackedThisTurn) attacker.ExtraAttacksRemaining--;
			else attacker.HasAttackedThisTurn = true;
			if (ai) _battle.EnemyActionPoints--;
			else _battle.PlayerActionPoints = --_ap;
		}

		var attack = new PassiveEventContext
		{
			EventKey = "BEFORE_ATTACK", SourceUnit = attacker, SubjectUnit = defender, AttackTarget = defender,
			AttackTargetSlot = defenderSlot.SlotIndex,
			AliveAllySlots = defenders.Where(slot => slot.Unit is { Alive: true, CountsForOutcome: true }).Select(slot => slot.SlotIndex).ToArray(),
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
			if (!ai && !free) GainExp(attacker, 2);
			AddLog($"[color=ffcc66]攻击[/color] {attacker.Name} → {defender.Name}：伤害 {damage}，反伤 {counter}。");
		}
		else AddLog($"[color=ff99aa]反制[/color] {attacker.Name} 的攻击被阻止。");
		if (!free) await CheckActionPointsZero(attackDeck.OwnerId, priorAp);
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
			AttackTargetSlot = targetSlot.SlotIndex, PendingDamage = DamageResolution.PreviewHpDamage(target, amount),
		};
		if (!skipResponses && await TriggerPassive(defenders, defenseDeck, hit.EventKey, hit))
		{
			_cardNotices.Play(targetSlot, BattleFeedback.Kind.Cancel, "抵消伤害");
			return 0;
		}
		var hp = target.Hp;
		var result = DamageResolution.Apply(new(source, target, null, raw), amount);
		if (result.Cancelled) _cardNotices.Play(targetSlot, BattleFeedback.Kind.Cancel, "替身生效");
		if (result.AbsorbedByShield > 0) _cardNotices.Play(targetSlot, BattleFeedback.Kind.Shield, $"护盾 −{result.AbsorbedByShield}");
		if (target.Hp != hp) _cardNotices.Play(targetSlot, target.Hp < hp ? BattleFeedback.Kind.Damage : BattleFeedback.Kind.Heal,
			$"{target.Hp - hp:+0;-0}");
		return result.FinalHpDamage;
	}

	private static int Retaliation(UnitState a, UnitState d)
	{
		if (!d.CanRetaliate || a.RuntimeFlags.Contains("retaliation_immune") || a.RuntimeFlags.Contains("stealth")) return 0;
		var amount = BattleRules.CalculateRetaliation(a, d);
		return a.Id == "hero_role_2" && a.SkillTurns > 0 ? Mathf.RoundToInt(amount * (a.Star >= 5 ? 1.2f : 1.4f)) : amount;
	}

	private static int PreviewHpDamage(UnitState target, int amount) => DamageResolution.PreviewHpDamage(target, DamageResolution.ModifyNormalDamage(target, amount));
	private async void ChooseCard(CardInstance card)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || !_deck.Hand.Contains(card)) return;
		if (_pendingCard != null && _pendingCard != card) CancelSelection(false);
		if (card.Definition.handler_key == "HEAVENLY_REINFORCEMENT" && (_playerDeployedThisTurn || _heroBag.Count == 0 || !_allies.Any(slot => slot.Unit?.Alive != true))) { BattleHint = "天降神兵需要未使用部署次数、剩余英雄和空位"; return; }
		if (card.Definition.handler_key == "BREAKER" && _allies.Count(s => CardApi.Eligible(s.Unit)) >= _enemies.Count(s => CardApi.Eligible(s.Unit))) { BattleHint = "破局者仅能在己方存活英雄较少时使用"; return; }
		if (!card.CanPlay) { BattleHint = $"「{card.Definition.display_name}」冷却剩余 {card.CooldownRemaining} 回合"; return; }
		ShowCardDetail(card);
		ClearCardPreviews();
		if (card.Definition.card_kind == CardDefinition.CardKind.Passive)
		{
			if (EffectiveCost(card) > _ap) { BattleHint = "行动点不足"; return; }
			if (_pendingCard == card && _pendingCardTarget == -3) { await RunBattleAction(() => PlacePassive(card)); return; }
			PrepareCardSelection(card, -3);
			var passiveIndex = _deck.Hand.IndexOf(card);
			if (passiveIndex >= 0 && _hand.GetChild(passiveIndex) is CardTile passiveTile) passiveTile.SetActionPreview("战门", "背面设置；再次点击确认");
			BattleHint = $"被动锦囊「{card.Definition.display_name}」已预览；再次点击该牌设置到战门";
			return;
		}
		if (!RequiresUnitTarget(card.Definition))
		{
			if (EffectiveCost(card) > _ap) { BattleHint = "行动点不足"; return; }
			if (_pendingCard == card && _pendingCardTarget == -2)
			{
				if (card.Definition.target_kind == CardDefinition.TargetKind.SelectCards &&
					(card.Definition.handler_key != "DISCARD_DRAW_AP" || _deck.Hand.Count > 1 && !_battle.PreventsDiscard("player")))
					BeginCompositeSelection(card, null);
				else await RunBattleAction(() => UseNoTargetCard(card));
			}
			else
			{
				PrepareCardSelection(card, -2);
				BattleHint = $"{card.Definition.display_name}　{NoTargetPreview(card)}　再次点击确认";
			}
			return;
		}
		var hasFreeSelfTarget = card.Definition.target_kind == CardDefinition.TargetKind.AllyHero && _allies.Any(slot => slot.Unit is { Alive: true, Id: "hero_role_3", Star: >= 5, FreeSelfCards: > 0 });
		if (EffectiveCost(card) > _ap && !hasFreeSelfTarget) { BattleHint = "行动点不足"; return; }
		PrepareCardSelection(card, -1); BattleHint = card.Definition.target_kind == CardDefinition.TargetKind.Enemy && !NeedsSource(card.Definition) ? $"锦囊「{card.Definition.display_name}」：请选择敌方英雄预览效果" : $"锦囊「{card.Definition.display_name}」：请选择我方英雄预览效果";
	}
	private static bool NeedsSource(CardDefinition definition) => definition.components.Source.Selector != "NONE" || definition.target_kind == CardDefinition.TargetKind.AllyEnemyPair;
	private void PrepareCardSelection(CardInstance card, int targetState) { _cardSelection = null; _pendingCard = card; _pendingCardTarget = targetState; _pendingHero = null; _allyIndex = _enemyIndex = -1; foreach (var slot in _allies.Concat(_enemies)) slot.ClearActionPreview(); _hand.SetSelected(_deck.Hand.IndexOf(card)); RefreshSelection(); }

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

	private Task UseEnemyCard(UnitSlot slot)
	{
		if (_pendingCard is not { } card) return Task.CompletedTask;
		if (card.Definition.handler_key == "GRAFT_BUFF" && _allyIndex >= 0)
		{
			BeginCompositeSelection(card, _allies[_allyIndex], slot);
			return Task.CompletedTask;
		}
		return ResolveActiveCard(card, _allyIndex >= 0 ? _allies[_allyIndex].Unit : null, slot.Unit, false);
	}

	private Task UseNoTargetCard(CardInstance card) => ResolveActiveCard(card, null, null, ai: false);

	private async Task ResolveActiveCard(CardInstance card, UnitState? source, UnitState? target, bool ai)
	{
		var owner = ai ? _aiDeck : _deck;
		var opposing = ai ? _deck : _aiDeck;
		var opposingSlots = ai ? _allies : _enemies;
		var definition = card.Definition;
		var apBefore = ai ? _battle.EnemyActionPoints : _ap;
		var opponentHand = opposing.Hand.Count;
		var cost = ai ? EffectiveCardCost(card, "ai", apBefore, source) : EffectivePlayerCost(card, source);
		var index = owner.Hand.IndexOf(card);
		if (index < 0 || !card.CanPlay) return;
		if (cost > apBefore)
		{
			if (!ai) BattleHint = $"需要 {cost} 点行动点，当前剩余 {apBefore} 点";
			return;
		}
		// 先腾出手牌位。结算中的牌不参与弃牌、抽牌洗回、随机选牌或手牌上限。
		owner.Hand.RemoveAt(index);
		void Reject(string reason)
		{
			owner.Hand.Insert(Math.Min(index, owner.Hand.Count), card);
			if (ai) return;
			CancelSelection(false);
			BattleHint = reason;
			RefreshAll();
		}
		var exec = CardContext(card, source, target, ai);
		if (!CardApi.ValidateActive(exec, out var error)) { Reject(error); return; }
		await AnimateCard(card, cost);
		var counterable = definition.handler_key != "TRUE_DAMAGE";
		var cancelled = counterable && _battle.RuntimeFlags.Remove($"cancel_active:{owner.OwnerId}");
		if (ai && counterable && _cancelNextEnemyEffect) { _cancelNextEnemyEffect = false; cancelled = true; }
		if (counterable && !cancelled && target != null && opposingSlots.Any(slot => slot.Unit == target))
			cancelled = await TriggerPassive(opposingSlots, opposing, "CARD_TARGETED", new()
			{
				EventKey = "CARD_TARGETED", SubjectOwnerId = owner.OwnerId, SubjectCard = card,
				SubjectUnit = target, SourceUnit = source,
			});

		var before = CaptureEffects();
		var previousStar = target?.Star ?? 0;
		_immediateResponses.Clear();
		if (!cancelled)
		{
			if (!_cardResolver.Resolve(exec, out error))
			{
				if (error == "CANCELLED") error = "当前条件无法发动这张锦囊";
				AddLog($"[color=ff6666]锦囊结算失败[/color] 「{definition.display_name}」{error}");
				Reject(error);
				return;
			}
			if (definition.handler_key == "STAR_UP" && target != null) await ApplyStarStats(target, previousStar, ai);
			if (definition.handler_key == "CICADA_ESCAPE") source!.RuntimeInts["cicada_applied_round"] = _turn;
			if (definition.handler_key == "BREAKER")
				foreach (var ally in ai ? _battle.EnemyUnits : _battle.PlayerUnits)
					if (ally.RuntimeInts.GetValueOrDefault("breaker_rounds") > 0)
						ally.RuntimeInts["breaker_applied_round"] = _turn;
		}
		var apAfterEffect = ai ? _battle.EnemyActionPoints : _battle.PlayerActionPoints;
		// X 费牌由脚本原子地支付并返还。被抵消时未执行脚本，仍须支付费用。
		var paidByScript = !cancelled && definition.handler_key is "CONSUME_AP_REFUND_NEXT" or "CONSUME_AP_DRAW_REFUND";
		var remaining = Math.Max(0, apAfterEffect - (paidByScript ? 0 : cost));
		if (ai) _aiApPeak = Math.Max(_aiApPeak, _battle.EnemyActionPoints = remaining);
		else
		{
			_battle.PlayerActionPoints = _ap = remaining;
			_playerApPeak = Math.Max(_playerApPeak, remaining);
			if (definition.id.ToString() == _freeCardId) _freeCardId = "";
			else if (IsScoutFree(card, source)) source!.FreeSelfCards--;
		}
		var result = cancelled ? "被抵消" : ActiveResultText(exec, before);
		owner.FinishPlayedCard(card);
		_battle.ConsumeNextActiveCostIncrease(owner.OwnerId);
		ConsumeChainDiscount(owner.OwnerId, card);

		if (_immediateResponses.Count > 0) result = string.Join(" · ", _immediateResponses.Append(result).Where(x => x.Length > 0));
		ShowEffects(card, before, result);
		if (cancelled)
		{
			var slot = target == null ? null : _allies.Concat(_enemies).FirstOrDefault(s => s.Unit == target);
			_cardNotices.Play(slot, BattleFeedback.Kind.Cancel, "抵消");
			await Announce($"「{definition.display_name}」被抵消");
		}
		else await TriggerPassive(opposingSlots, opposing, "AFTER_CARD_RESOLVE", new()
		{
			EventKey = "AFTER_CARD_RESOLVE", SubjectCard = card, SubjectOwnerId = owner.OwnerId,
		});
		await CheckHandEmpty(owner);
		if (opponentHand > 0 && opposing.Hand.Count == 0) await CheckHandEmpty(opposing);
		await CheckActionPointsZero(owner.OwnerId, apBefore);
		await MarkDefeated();
		if (!ai)
		{
			CancelSelection(false);
			if (!_battle.IsFinished) BattleHint = _status.Text;
		}
		RefreshAll();
	}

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
		if (gate < 0) { BattleHint = $"战门最多放置 {BattleState.PassiveGateCapacity} 张伏牌"; return; }
		if (!_battle.TryPlacePassive("player", gate, card, out var error)) { BattleHint = error; return; }
		if (!_deck.SetPassive(card)) { _battle.RemovePassive(card); BattleHint = "被动锦囊盖放失败"; return; }
		var priorAp = _ap;
		_battle.PlayerActionPoints = _ap -= EffectiveCost(card);
		if (card.Definition.id.ToString() == _freeCardId) _freeCardId = "";
		await OnPassivePlaced(card, _deck, gate, priorAp);
		CancelSelection(false);
		if (!_battle.IsFinished && _battle.Passives.Any(p => p.Card == card) && !card.FaceUp)
			BattleHint = $"「{card.Definition.display_name}」已盖放在我方 {gate + 1} 号战门";
		else if (!_battle.IsFinished) BattleHint = _status.Text;
		RefreshAll();
	}

	private async Task OnPassivePlaced(CardInstance card, DeckState owner, int gate, int priorAp)
	{
		var ai = owner == _aiDeck;
		var ownSlots = ai ? _enemies : _allies;
		var enemySlots = ai ? _allies : _enemies;
		var opponent = ai ? _deck : _aiDeck;
		AddLog($"[color=99bbff]战门[/color] {(ai ? "敌方" : "我方")}背面设置了被动锦囊（第 {gate + 1} 张）。");
		// 揭穿发生在神器的即刻效果之前。只有刚放下且仍留在战门的这张牌能响应 ON_PLACED。
		await TriggerPassive(enemySlots, opponent, "PASSIVE_SET", new()
		{
			EventKey = "PASSIVE_SET", SubjectCard = card, SubjectOwnerId = owner.OwnerId, SubjectSlotIndex = gate,
		});
		if (card.Definition.trigger_keys.Contains("ON_PLACED") && _battle.Passives.Any(p => p.Card == card))
			await TriggerPassive(ownSlots, owner, "ON_PLACED", new()
			{
				EventKey = "ON_PLACED", SubjectCard = card, SubjectOwnerId = owner.OwnerId, SubjectSlotIndex = gate,
			});
		await CheckHandEmpty(owner);
		await CheckActionPointsZero(owner.OwnerId, priorAp);
		await CheckEnemyEmptySlots();
		await MarkDefeated();
	}
	private void GainExp(UnitState u, int n) { u.Exp += n; AddLog($"[color=aaddff]经验[/color] {u.Name} 当前 EXP {u.Exp}；升星仅由升星牌触发。"); }
	private async Task CheckActionPointsZero(string ownerId, int priorAp)
	{
		var player = ownerId == "player";
		if (priorAp <= 0 || _battle.IsFinished || (player ? _battle.PlayerActionPoints : _battle.EnemyActionPoints) != 0) return;
		await TriggerPassive(player ? _allies : _enemies, player ? _deck : _aiDeck, "ACTION_POINTS_ZERO", new()
		{
			EventKey = "ACTION_POINTS_ZERO", SubjectOwnerId = ownerId,
			MaximumActionPoints = Math.Max(priorAp, player ? _playerApPeak : _aiApPeak),
		});
	}

	private async Task CheckHandEmpty(DeckState owner)
	{
		if (_battle.IsFinished || owner.Hand.Count != 0) return;
		await TriggerPassive(owner == _deck ? _allies : _enemies, owner, "HAND_EMPTY",
			new() { EventKey = "HAND_EMPTY", SubjectOwnerId = owner.OwnerId });
	}
	public void DrawOne() { if (_battle.IsFinished) return; if (_deck.Hand.Count >= DeckState.HandLimit) { BattleHint = $"手牌已满（上限 {DeckState.HandLimit} 张）"; return; } var result = _deck.Draw(); if (result.Count > 0) AudioManager.Instance?.PlaySfx(GameSfx.DrawCard); BattleHint = result.Count == 0 ? "没有可抽的牌" : $"抽到「{result[0].Definition.display_name}」"; RefreshAll(); }
	public bool RequiresHeroDeployment() => !_playerDeployedThisTurn && _heroBag.Count > 0 && _allies.Any(slot => slot.Unit?.Alive != true);
	private bool RequiresAiHeroDeployment() => !_aiDeployedThisTurn && _aiHeroBag.Count > 0 && _enemies.Any(slot => slot.Unit?.Alive != true);

	private async Task EndTurn()
	{
		if (RequiresHeroDeployment()) { BattleHint = "本回合必须先部署一名英雄；英雄牌为空或战场已满时才可跳过"; return; }
		CancelSelection(false);
		AudioManager.Instance?.PlaySfx(GameSfx.NextRound);
		await FinishTurn(_allies, _deck);
		if (_battle.IsFinished) return;

		BattleHint = "敌方回合，正在结算……";
		_banner.SetEnemyPhase(true);
		try { await EnemyPhase(); }
		finally { if (IsInsideTree()) _banner.SetEnemyPhase(false); }
		if (_battle.IsFinished) return;

		TickFullRounds();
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

		_playerDeployedThisTurn = false;
		_playerBattlePhaseSkipped = false;
		ResetAttackFlags(_allies);
		_battle.PlayerActionPoints = _ap = CalculateNextTurnActionPoints(_battle.PlayerZeroNextTurnActionPoints, _battle.PlayerNextTurnActionPointsOverride, _battle.PlayerNextTurnBonus, _rules.PlayerStartingAp);
		_apMaximum = Math.Max(1, _ap == 0 ? _rules.PlayerStartingAp : _ap);
		_playerApPeak = _ap;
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
		_playerApPeak = _ap = _battle.PlayerActionPoints;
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

		await MarkDefeated();
		RefreshBattleTitle();
		if (!_battle.IsFinished) BattleHint = _playerBattlePhaseSkipped ? "本回合战斗阶段被跳过，部署后可结束回合" : "新回合：行动点恢复，自动抽牌";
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
		await ResolveChargedAttacks(row, owner == _aiDeck);
		if (_battle.IsFinished) return;
		TickOwnerEndStatuses(owner.OwnerId);
		TickGrudge(row);
		var discardProtected = _battle.PreventsDiscard(owner.OwnerId);
		var discarded = owner.DiscardRemainingHand(discardProtected);
		AddLog(discardProtected ? "[color=75d7ff]神器2[/color] 未使用手牌被保留。" : $"[color=75d7ff]回合整理[/color] 未使用的 {discarded} 张手牌进入弃牌堆。");
		if (owner == _deck) _battle.PlayerActionPoints = _ap = 0;
		else _battle.EnemyActionPoints = 0;
		await MarkDefeated();
	}
	private void CancelSelection(bool update = true) { _pendingHero = null; _pendingCard = null; _cardSelection = null; if (IsInstanceValid(_cardChoiceDialog)) _cardChoiceDialog.Hide(); _pendingCardTarget = _allyIndex = _enemyIndex = -1; _hand.SetSelected(-1); ClearCardPreviews(); _rightSidebar.ShowCommanderOverview(); foreach (var s in _allies.Concat(_enemies)) s.ClearActionPreview(); if (update) BattleHint = "已取消选择"; RefreshSelection(); }

	private async Task EnemyPhase()
	{
		_aiDeck.TickCooldowns();
		_battle.EnemyActionPoints = CalculateNextTurnActionPoints(_battle.EnemyZeroNextTurnActionPoints, _battle.EnemyNextTurnActionPointsOverride, _battle.EnemyNextTurnBonus, _rules.EnemyStartingAp);
		_aiApPeak = _battle.EnemyActionPoints;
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
		_cardNotices.Play(slot, BattleFeedback.Kind.Deploy, "登场");
		await slot.PlayDeployAnimation();
		AddLog($"[color=ff8888]AI免费部署[/color] {hero.Definition.display_name} 进入敌方 {slot.SlotIndex + 1} 号位。");
	}
	private bool DeployReserveHeroFromCard(int sourceStar, bool ai)
	{
		var bag = ai ? _aiHeroBag : _heroBag; var row = ai ? _enemies : _allies;
		if ((ai ? _aiDeployedThisTurn : _playerDeployedThisTurn) || bag.Count == 0) return false; var slot = row.FirstOrDefault(s => s.Unit?.Alive != true); if (slot == null) return false;
		var hero = bag[_battle.Random.Next(bag.Count)]; var unit = hero.Deploy(); unit.Star = 1; unit.RuntimeInts["temporary_rounds"] = 2; unit.RuntimeInts["temporary_applied_round"] = _turn; unit.RuntimeInts["temporary_release_star"] = sourceStar; slot.SetUnit(unit); _battle.SetSlotUnit(ai ? "ai" : "player", slot.SlotIndex, unit); bag.Remove(hero); _battle.DecrementReserveHero(ai ? "ai" : "player"); if (ai) _aiDeployedThisTurn = true; else _playerDeployedThisTurn = true; AddLog($"[color=ffd75a]天降神兵[/color] {unit.Name} 临时部署到 {slot.SlotIndex + 1} 号位。"); return true;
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
			var priorAp = _battle.EnemyActionPoints;
			_battle.EnemyActionPoints -= AiEffectiveCost(card);
			await OnPassivePlaced(card, _aiDeck, gateIndex, priorAp);
			return;
		}

		var allies = _enemies.Where(slot => CardApi.Eligible(slot.Unit)).Select(slot => slot.Unit!).ToList();
		var enemies = _allies.Where(slot => CardApi.Eligible(slot.Unit)).Select(slot => slot.Unit!).ToList();
		var source = allies.Count > 0 ? allies[_battle.Random.Next(allies.Count)] : null;
		if (card.Definition.handler_key == "BACKLASH_CURSE")
			source = allies.Where(u => EffectiveCardCost(card, "ai", _battle.EnemyActionPoints, u) <= _battle.EnemyActionPoints)
				.MaxBy(u => u.Star);
		if (card.Definition.handler_key == "HEAL_PERCENT") source = allies.MinBy(unit => (float)unit.Hp / unit.MaxHp);
		if (card.Definition.handler_key == "GRAFT_BUFF") enemies.RemoveAll(u => ExpansionActiveEffects.TransferableBuffs(u).Count == 0);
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
		var own = _enemies.Count(slot => CardApi.Eligible(slot.Unit));
		var opposing = _allies.Count(slot => CardApi.Eligible(slot.Unit));
		return card.Definition.handler_key switch
		{
			"HEAVENLY_REINFORCEMENT" => !_aiDeployedThisTurn && _aiHeroBag.Count > 0 && own > 0 && _enemies.Any(s => s.Unit?.Alive != true),
			"BACKLASH_CURSE" => _enemies.Any(s => CardApi.Eligible(s.Unit) &&
				EffectiveCardCost(card, "ai", _battle.EnemyActionPoints, s.Unit) <= _battle.EnemyActionPoints),
			"GRAFT_BUFF" => own > 0 && _allies.Any(s => CardApi.Eligible(s.Unit) && ExpansionActiveEffects.TransferableBuffs(s.Unit!).Count > 0),
			"SELECT_FROM_PILES" => _aiDeck.DiscardPile.Count + _aiDeck.DrawPile.Count > 0,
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
		if (_battle.IsFinished) return false;
		var ownerId = ownerDeck.OwnerId;
		var opponent = ownerDeck == _deck ? _aiDeck : _deck;
		var current = context ?? new PassiveEventContext { EventKey = eventKey };
		var previous = _battle.CurrentPassiveEvent;
		_battle.CurrentPassiveEvent = current;
		try
		{
			SynchronizeBattleState();
			var opponentHandBefore = opponent.Hand.Count;
			var cancelled = false;
			var responded = false;
			foreach (var placed in _battle.MatchingPassives(ownerId, eventKey).ToArray())
			{
				// 前一张伏牌可能使目标复活、献祭后续伏牌或已占据空位，逐张重新确认。
				if (!PassiveTriggerResolver.CanTrigger(placed, current, _battle)) continue;
				var card = placed.Card;
				if (cancelled && card.Definition.handler_key == "SKIP_ENEMY_BATTLE_PHASE") continue;
				if (card.Definition.handler_key == "REDIRECT_ATTACK" && RedirectTargets(slots, current).Length == 0) continue;
				if (!PassiveTriggerResolver.StaysInGate(card, eventKey)) _battle.RemovePassive(card);
				responded = true;
				cancelled |= await ResolveTriggeredPassive(ownerDeck, card, current);
				if (eventKey is "ENEMY_SLOT_EMPTY" or "HAND_EMPTY") break;
				if (cancelled && eventKey is ("BEFORE_ATTACK" or "BEFORE_DAMAGE" or "BEFORE_DRAW")) break;
			}
			if (eventKey == "PASSIVE_SET")
			{
				// 战门里的揭穿有优先权。目标已离场就不再花费手里的第二张。
				var expose = ownerDeck.Hand.FirstOrDefault(c => c.Definition.handler_key == "COUNTER_PASSIVE_SET" && c.CanPlay);
				var fromHand = expose != null && _battle.Passives.Any(p => p.OwnerId == opponent.OwnerId && p.Card == current.SubjectCard)
					&& ownerDeck.SetPassive(expose);
				if (fromHand) await ResolveTriggeredPassive(ownerDeck, expose!, current);
				await ApplyInvalidatedPassives();
				if (fromHand) await CheckHandEmpty(ownerDeck);
			}
			// 正常翻开伏牌不消耗急救次数，抽牌被阻止时也不会立即从弃牌堆再次发动同一张牌。
			if (eventKey == "HAND_EMPTY" && !responded && ownerDeck.Hand.Count == 0)
			{
				var emergency = ownerDeck.DrawPile.Concat(ownerDeck.DiscardPile).FirstOrDefault(card => card.Definition.handler_key == "EMERGENCY_DRAW" && !card.EmergencyUsed && card.CanPlay);
				if (emergency != null && _battle.RuntimeFlags.Add($"emergency_used:{ownerId}"))
				{
					ownerDeck.DrawPile.Remove(emergency);
					ownerDeck.DiscardPile.Remove(emergency);
					emergency.EmergencyUsed = true;
					await ResolveTriggeredPassive(ownerDeck, emergency, current, emergency: true);
					emergency.CooldownRemaining = Param(emergency.Definition, "emergency_cooldown", 3);
				}
			}
			if (opponentHandBefore > 0 && eventKey == "BEFORE_ATTACK") await CheckHandEmpty(opponent);
			return cancelled;
		}
		finally
		{
			_battle.CurrentPassiveEvent = previous;
			_ap = _battle.PlayerActionPoints;
		}
	}

	private async Task<bool> ResolveTriggeredPassive(DeckState ownerDeck, CardInstance card, PassiveEventContext current, bool emergency = false)
	{
		var ownerId = ownerDeck.OwnerId;
		var handler = card.Definition.handler_key;
		var latchOnly = handler == "MIRROR_ILLUSION" || (handler == "DELAYED_FUSE" && card.RuntimeInts.GetValueOrDefault("latent", 2) > 1);
		var name = card.Definition.display_name;
		var reason = handler switch
		{
			"BLOOD_SACRIFICE" when ExpansionPassiveEffects.Sacrifices(_battle, ownerId, card).Length == 0 => "没有可献祭的伏牌",
			"CHAIN_REACTION" when !_battle.Passives.Any(p => p.OwnerId == ownerId && PassiveTriggerResolver.CanChain(p.Card)) => "没有可连锁的伏牌",
			"DRAGNET" when (ownerDeck == _deck ? _aiDeck : _deck).Hand.Count == 0 => "对方没有手牌，攻击继续",
			_ => ""
		};
		if (reason.Length != 0)
		{
			await Announce($"「{name}」失效 · {reason}");
			AddLog($"[color=ff99aa]伏牌失效[/color] 「{name}」{reason}。");
			await ResolveMirrors(card, ownerId, false);
			PassiveTriggerResolver.FinishLeaving(ownerDeck, card, resolved: false);
			return false;
		}
		if (!latchOnly)
		{
			card.FaceUp = true;
			await AnimateCard(card);
			await Announce(emergency ? $"急救「{name}」自动发动" : $"被动锦囊「{name}」发动");
			await ChoosePassiveResponse(ownerDeck, card, current);
		}
		var exec = CardContext(card, current.SourceUnit, current.SubjectUnit, ai: ownerId == "ai");
		var priorAp = ownerDeck == _deck ? _battle.EnemyActionPoints : _battle.PlayerActionPoints;
		var before = CaptureEffects();
		var resolved = _cardResolver.Resolve(exec, out var error) || error == "CANCELLED" && exec.Cancelled;
		if (!resolved) AddLog($"[color=ff6666]伏牌结算失败[/color] 「{name}」{error}");
		else if (!latchOnly)
		{
			if (PassiveTriggerResolver.ResolveChain(exec)) AddLog($"[color=ffcc88]连锁[/color] 「{name}」的效果额外结算一次。");
			if (handler == "SUMMON_DELAYED_RABBIT") ApplyPendingSummons();
			ShowEffects(card, before, PassiveResultText(exec, current));
			AddLog($"[color=ff99aa]{(emergency ? "急救" : "被动锦囊")}[/color] {(ownerDeck == _deck ? "我方" : "敌方")}「{name}」已结算。");
		}
		if (!latchOnly) await ResolveMirrors(card, ownerId, resolved);
		if (!_battle.Passives.Any(item => item.Card == card)) PassiveTriggerResolver.FinishLeaving(ownerDeck, card, resolved);
		if (handler == "ENERGY_SIPHON") await CheckActionPointsZero(exec.OpponentDeck.OwnerId, priorAp);
		return resolved && exec.Cancelled;
	}

	private static string PassiveResultText(CardExecutionContext exec, PassiveEventContext current) => exec.Card.Definition.handler_key switch
	{
		"CANCEL_DAMAGE" or "SUBSTITUTION" => "本次伤害已阻止",
		"COUNTER_PASSIVE_SET" => "对方新设置的伏牌失效",
		"INCREASE_NEXT_COST" => "对方下一张主动锦囊费用 +1",
		"CANCEL_DRAW" => "阻止本次抽牌",
		"REDIRECT_ATTACK" => $"攻击目标改为 {current.RedirectSlot + 1} 号位",
		"SKIP_ENEMY_BATTLE_PHASE" => "对方跳过本次战斗阶段",
		"PREVENT_DISCARD" => "手牌受到弃置保护",
		"GAMBLE_AP" => (exec.OwnerDeck.OwnerId == "player" ? exec.State.PlayerActionPoints : exec.State.EnemyActionPoints) > 0
			? "行动点恢复至本回合上限" : "下回合初始行动点 -3",
		"SUMMON_DELAYED_RABBIT" => $"兔子占据 {current.SubjectSlotIndex + 1} 号位",
		"CHAIN_REACTION" => "另一张伏牌获得连锁强化",
		"SOUL_CONTRACT" or "DRAGNET" when exec.Cancelled => "本次攻击已阻止",
		_ => $"{exec.Card.Definition.display_name} 已结算"
	};

	private static UnitSlot[] RedirectTargets(IEnumerable<UnitSlot> slots, PassiveEventContext current) =>
		slots.Where(s => s.SlotIndex != current.AttackTargetSlot && s.Unit is { Alive: true, CountsForOutcome: true }
			&& current.AliveAllySlots.Contains(s.SlotIndex)).ToArray();

	private async Task ChoosePassiveResponse(DeckState owner, CardInstance card, PassiveEventContext current)
	{
		var handler = card.Definition.handler_key;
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
		if (handler == "REDIRECT_ATTACK")
		{
			var targets = RedirectTargets(owner == _deck ? _allies : _enemies, current);
			var selected = owner == _deck && targets.Length > 1
				? await AskPick("背刺 · 选择承受攻击的英雄", targets.Select(s => $"{s.SlotIndex + 1} 号位 · {s.Unit!.Name}").ToArray())
				: 0;
			current.RedirectSlot = targets[selected].SlotIndex;
		}
		if (handler == "BLOOD_SACRIFICE")
		{
			var candidates = ExpansionPassiveEffects.Sacrifices(_battle, owner.OwnerId, card);
			var selected = owner == _deck && candidates.Length > 1
				? await AskPick("血祭 · 选择献祭的伏牌", candidates.Select(c =>
					$"战门 {_battle.Passives.First(p => p.Card == c).SlotIndex + 1} · {c.Definition.display_name}").ToArray())
				: 0;
			current.SacrificeCard = candidates[selected];
		}
	}

	private async Task<bool> AskBattleChoice(string title, string body, string confirm, string cancel)
	{
		var dialog = new ConfirmationDialog { Title = title, DialogText = body, OkButtonText = confirm, CancelButtonText = cancel, Exclusive = true };
		var choice = new TaskCompletionSource<bool>();
		dialog.Confirmed += () => choice.TrySetResult(true);
		dialog.Canceled += () => choice.TrySetResult(false);
		AddChild(dialog);
		AcademyStyle.Dialog(dialog);
		dialog.PopupCentered();
		var selected = await choice.Task;
		dialog.QueueFree();
		return selected;
	}
	private async Task ResolveMirrors(CardInstance subject, string subjectOwnerId, bool resolved)
	{
		foreach (var placed in BoundMirrors(subject, subjectOwnerId))
		{
			if (resolved) { placed.Card.FaceUp = true; await AnimateCard(placed.Card); }
			ApplyMirror(placed, subject, resolved);
		}
	}
	private async Task CheckEnemyEmptySlots()
	{
		// 先处理死亡响应。尚可能复活的单位不能被兔子覆盖。
		foreach (var owner in new[] { _deck, _aiDeck })
		{
			var player = owner == _deck;
			var row = player ? _enemies : _allies;
			foreach (var slot in row.Where(s => s.Unit is null or { Alive: false, DeathHandled: true }).OrderBy(s => s.SlotIndex))
			{
				if (!_battle.MatchingPassives(owner.OwnerId, "ENEMY_SLOT_EMPTY").Any()) break;
				await TriggerPassive(player ? _allies : _enemies, owner, "ENEMY_SLOT_EMPTY", new()
				{
					EventKey = "ENEMY_SLOT_EMPTY", SubjectSlotIndex = slot.SlotIndex, SubjectOwnerId = player ? "ai" : "player"
				});
			}
		}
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
	private async Task ApplyInvalidatedPassives()
	{
		var invalidated = _battle.InvalidatedPassives.ToArray();
		_battle.InvalidatedPassives.Clear();
		foreach (var (ownerId, _, card) in invalidated)
		{
			var exec = CardContext(card, ai: ownerId == "ai");
			var notice = $"{(ownerId == "ai" ? "敌方" : "我方")}「{card.Definition.display_name}」被揭穿";
			await Announce(notice);
			var before = CaptureEffects();
			ExpansionPassiveEffects.OnInvalidated(exec);
			PassiveTriggerResolver.FinishLeaving(exec.OwnerDeck, card, resolved: false);
			if (card.Definition.handler_key is "DYING_WISH" or "DELAYED_FUSE")
				ShowEffects(card, before, card.Definition.handler_key == "DYING_WISH" ? "遗言生效" : "引信反噬");
			AddLog($"[color=ff99aa]反制[/color] {notice}。");
		}
	}

	private async Task AnimateAttack(UnitSlot a, UnitSlot d) { BattleHint = $"{a.Unit!.Name} 锁定 {d.Unit!.Name}，准备结算……"; _cardNotices.Strike(a, d); AudioManager.Instance?.PlayAttackFor(a.Unit.Type); await Task.WhenAll(a.PlayAttackPose(), d.PlayHitPose()); }
	private async Task Announce(string text) { var label = N<Label>("Announcement"); label.Text = text; label.Visible = true; label.Modulate = new(1.35f, 1.25f, .65f, 0); var t = CreateTween(); t.TweenProperty(label, "modulate:a", 1, .12); t.TweenInterval(.5); t.TweenProperty(label, "modulate:a", 0, .18); await ToSignal(t, Tween.SignalName.Finished); label.Visible = false; }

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
				_cardNotices.Play(heavy, BattleFeedback.Kind.Shield, $"护盾 +{_rules.EnemyRallyShield}");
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
		{
			if (s.Unit is not { Alive: false }) continue;
			if (newlyDead.Any(item => item.Unit == s.Unit)) _cardNotices.Play(s, BattleFeedback.Kind.Defeat, "击破");
			s.Refresh();
		}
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
		BattleHint = resultText;
		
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
	private void ApplyLeaderBonus() { if (_leaderId == "hero_role_1") foreach (var s in _allies.Where(s => s.Unit != null)) { s.Unit!.MaxHp += GuardHpBonus; s.Unit.Hp += GuardHpBonus; s.Refresh(); } else if (_leaderId == "hero_role_3") AssignFreeCard(); AddLog("[color=ffee88]队长[/color] 第一名部署英雄成为队长，队长加成开始生效。"); }
	private bool LeaderIsStarTwo() => _allies.Any(s => s.Unit is { Star: >= 2 } u && u.Id == _leaderId);
	private void AssignFreeCard() { _freeCardId = ""; if (((_leaderId == "hero_role_3" && _leaderTurns > 0) || _allies.Any(s => s.Unit is { Id: "hero_role_3", Star: >= 2 })) && _deck.Hand.Count > 0) _freeCardId = _deck.Hand[_battle.Random.Next(_deck.Hand.Count)].Definition.id.ToString(); }
	private static bool IsScoutFree(CardInstance card, UnitState? source) =>
		card.Definition.target_kind == CardDefinition.TargetKind.AllyHero && source is { Id: "hero_role_3", Star: >= 5, FreeSelfCards: > 0 };

	private int EffectiveCost(CardInstance card) => EffectivePlayerCost(card,
		_pendingCard == card && _allyIndex >= 0 ? _allies[_allyIndex].Unit : null);

	private int EffectivePlayerCost(CardInstance card, UnitState? source) =>
		(card.Definition.id.ToString() == _freeCardId && card.Definition.cost_mode is not ("VARIABLE_AP" or "ALL_CURRENT")) || IsScoutFree(card, source)
			? 0 : EffectiveCardCost(card, "player", _ap, source);

	private int EffectiveCardCost(CardInstance card, string ownerId, int availableAp, UnitState? source = null)
	{
		var baseCost = card.CurrentCost(availableAp, BattleState.DefaultActionPoints);
		if (card.Definition.card_kind != CardDefinition.CardKind.Active || card.Definition.cost_mode is "VARIABLE_AP" or "ALL_CURRENT")
			return baseCost;
		if (card.Definition.handler_key == "BACKLASH_CURSE" && source?.Star >= 4 && card.RuntimeCostOverride < 0) baseCost++;
		var discount = card.Definition.handler_key == "CHAIN_SCHEME" ? 0 : _battle.RuntimeInts.GetValueOrDefault($"chain:{ownerId}");
		return Math.Max(0, baseCost + _battle.NextActiveCostIncrease(ownerId) - discount);
	}
	private void ConsumeChainDiscount(string ownerId, CardInstance card)
	{
		var key = $"chain:{ownerId}";
		if (!_battle.RuntimeInts.ContainsKey(key) || card.Definition.card_kind != CardDefinition.CardKind.Active || card.Definition.handler_key == "CHAIN_SCHEME" || card.Definition.cost_mode == "VARIABLE_AP") return;
		var undiscounted = card.CurrentCost(ownerId == "player" ? _ap : _battle.EnemyActionPoints, BattleState.DefaultActionPoints);
		if (undiscounted <= 0) DrawWithResponses(ownerId == "player" ? _deck : _aiDeck, 1);
		_battle.RuntimeInts.Remove(key); _battle.RuntimeInts.Remove($"chain_keep:{ownerId}");
	}
	internal static int CalculateNextTurnActionPoints(bool forcedZero, int? actionPointsOverride, int bonus, int baseline = BattleState.DefaultActionPoints) => Math.Max(0, forcedZero ? 0 : (actionPointsOverride ?? baseline) + bonus);
	private void OpenSkillDialog()
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped) return;
		if (_allyIndex < 0 || _allies[_allyIndex].Unit == null) { BattleHint = "请先选择我方英雄"; return; }
		var u = _allies[_allyIndex].Unit!; if (u.CeasefireTurns > 0) { BattleHint = "沉默期间无法使用技能"; return; } if (u.Cooldown > 0) { BattleHint = $"技能冷却剩余 {u.Cooldown} 回合"; return; }
		var list = N<VBoxContainer>("SkillList");
		Clear(list);
		list.AddThemeConstantOverride("separation", 12);
		var d = (HeroDefinition)u.Definition;
		var texts = new List<string> { d.skill_1_text };
		if (!string.IsNullOrEmpty(d.skill_2_text)) texts.Add(d.skill_2_text);
		for (var i = 0; i < texts.Count; i++)
		{
			var index = i;
			var button = new Button
			{
				Text = $"技能 {i + 1}\n{texts[i]}",
				AutowrapMode = TextServer.AutowrapMode.WordSmart,
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				SizeFlagsVertical = SizeFlags.ExpandFill,
				CustomMinimumSize = new Vector2(0, 96)
			};
			AcademyStyle.Button(button, compact: true);
			button.Pressed += () => ExecuteSkill(index);
			list.AddChild(button);
		}
		var width = Mathf.Clamp(Mathf.RoundToInt(GetViewportRect().Size.X * .46f), 480, 820);
		N<AcceptDialog>("SkillDialog").PopupCenteredClamped(new Vector2I(width, 112 + texts.Count * 120), .9f);
	}
	private void ContextSkillRequested(UnitSlot slot)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || slot.Unit?.Alive != true || slot.Side != "ally") return;
		if (_pendingCard != null) CancelSelection(false);
		var currentTarget = _allyIndex == slot.SlotIndex ? _enemyIndex : -1;
		_allyIndex = slot.SlotIndex;
		_enemyIndex = currentTarget;
		RefreshSelection();
		OpenSkillDialog();
	}
	public async void ExecuteSkill(int skill)
	{
		if (BattleInputLocked || _playerBattlePhaseSkipped || _allyIndex < 0 || _allies[_allyIndex].Unit is not { Alive: true, Cooldown: <= 0, CeasefireTurns: <= 0 }) return;
		var u = _allies[_allyIndex].Unit!; var id = u.Id; if (id == "hero_role_4" && (_enemyIndex < 0 || _enemies[_enemyIndex].Unit == null)) { N<AcceptDialog>("SkillDialog").Hide(); BattleHint = "祭司技能需要先选择敌方目标"; return; }
		var priorAp = _ap;
		var enemyHand = _aiDeck.Hand.Count;
		var before = CaptureEffects();
		if (id == "hero_role_1") u.TauntTurns = u.Star >= 5 ? 3 : 2;
		else if (id == "hero_role_2") u.SkillTurns = 2;
		else if (id == "hero_role_3")
		{
			if (!_battle.PreventsDiscard("ai"))
				foreach (var card in _aiDeck.Hand.Take(2).ToArray()) _aiDeck.Discard(card);
			_battle.PlayerActionPoints = _ap = 0;
		}
		else if (id == "hero_role_4") { var target = _enemies[_enemyIndex].Unit!; if (skill == 0) { var down = Math.Min(2, target.Attack); target.Attack -= down; target.AttackRestore += down; target.DebuffTurns = 3; } else { u.LinkedEnemy = _enemyIndex; u.LinkTurns = 2; } u.Hp = Math.Min(u.MaxHp, u.Hp + Mathf.RoundToInt(u.Hp * (u.Star >= 5 ? .1f : .05f))); }
		var d = (HeroDefinition)u.Definition; u.Cooldown = Math.Max(0, d.skill_cooldown - (u.Star >= 2 && id == "hero_role_4" ? 1 : 0) - (_leaderId == "hero_role_4" && _leaderTurns > 0 ? 1 : 0)); AddLog($"[color=99ddff]技能[/color] {u.Name} 使用技能 {skill + 1}。"); N<AcceptDialog>("SkillDialog").Hide(); RefreshAll();
		DisplayEffectChanges(before);
		_ = PresentPose(_allies[_allyIndex].PlaySkillPose());
		if (id == "hero_role_3")
			await RunBattleAction(async () =>
			{
				if (enemyHand > 0) await CheckHandEmpty(_aiDeck);
				await CheckActionPointsZero("player", priorAp);
				RefreshAll();
			});
	}

	private static void TickGrudge(IEnumerable<UnitSlot> slots)
	{
		foreach (var slot in slots) if (slot.Unit is { } unit) CardApi.TickGrudge(unit);
	}
	private void TickStatuses() { if (_leaderTurns > 0) _leaderTurns--; foreach (var s in _allies.Where(s => s.Unit != null)) { var u = s.Unit!; u.Cooldown = Math.Max(0, u.Cooldown - 1); u.SkillTurns = Math.Max(0, u.SkillTurns - 1); u.TauntTurns = Math.Max(0, u.TauntTurns - 1); u.CeasefireTurns = Math.Max(0, u.CeasefireTurns - 1); if (u.LinkTurns > 0) { if (u.LinkedEnemy >= 0 && _enemies[u.LinkedEnemy].Unit != null) { u.Attack = Math.Max(0, u.Attack - 1); _enemies[u.LinkedEnemy].Unit!.Attack = Math.Max(0, _enemies[u.LinkedEnemy].Unit!.Attack - 1); } u.LinkTurns--; } } foreach (var s in _enemies.Where(s => s.Unit != null)) { var u = s.Unit!; u.CeasefireTurns = Math.Max(0, u.CeasefireTurns - 1); if (u.DebuffTurns > 0 && --u.DebuffTurns == 0) { u.Attack += u.AttackRestore; u.AttackRestore = 0; } } }
	private async Task TickOwnerStartStatuses(string ownerId)
	{
		var before = CaptureEffects();
		var row = ownerId == "player" ? _allies : _enemies;
		var fatigue = _rules.FatigueFromRound > 0 && _turn >= _rules.FatigueFromRound ? (_turn - _rules.FatigueFromRound + 1) * 3 : 0;
		if (fatigue > 0)
			AddLog($"[color=ffcc66]竞技疲劳[/color] {(ownerId == "player" ? "我方" : "敌方")}所有英雄受到 {fatigue} 点穿盾伤害。");
		foreach (var slot in row.Where(s => s.Unit?.Alive == true))
		{
			var unit = slot.Unit!; var marks = unit.RuntimeInts.GetValueOrDefault("flame_marks");
			if (marks > 0) ApplyCardDamage(new(null, unit, null, marks * 3, "STATUS"), marks * 3);
			if (fatigue > 0 && unit.Alive && unit.CountsForOutcome)
				DamageResolution.Apply(new(null, unit, null, fatigue, "FATIGUE", BypassShield: true), fatigue);
		}
		DisplayEffectChanges(before);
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
			unit.RuntimeFlags.Remove("rest_no_attack");
			CardApi.EndOwnTurnBuffs(unit);
			if (unit.RuntimeFlags.Remove("stealth")) { unit.Attack = Math.Max(0, unit.Attack - unit.RuntimeInts.GetValueOrDefault("stealth_bonus")); unit.RuntimeInts.Remove("stealth_bonus"); }

			if (unit.RuntimeInts.GetValueOrDefault("breaker_rounds") == 0) EndBreaker(unit);
			if (unit.RuntimeInts.TryGetValue("final_defense_turns", out var finalTurns) && --finalTurns <= 0) { unit.Attack = Math.Max(0, unit.Attack - unit.RuntimeInts.GetValueOrDefault("final_defense_bonus")); unit.RuntimeInts.Remove("final_defense_bonus"); unit.RuntimeInts.Remove("final_defense_turns"); unit.RuntimeFlags.Remove("retaliation_immune"); } else if (finalTurns > 0) unit.RuntimeInts["final_defense_turns"] = finalTurns;

		}
		SynchronizeBattleState();
	}
	public void RefreshAll()
	{
		SynchronizeBattleState();
		_playerApPeak = Math.Max(_playerApPeak, _ap);
		_apMaximum = Math.Max(_apMaximum, _ap);
		if (_allies.Count(s => s.Unit is { Alive: true }) + _enemies.Count(s => s.Unit is { Alive: true }) >= 10) _bgm?.ActivateLayer();
		_turnControl.SetActionPoints(_ap, _apMaximum, _ap <= 0 || !HasObviousLegalAction());
		RefreshHeroList();
		foreach (var slot in _allies.Concat(_enemies)) slot.Refresh();
		UpdatePile("DrawPile", "抽牌堆", _deck.DrawPile.Count);
		UpdatePile("DiscardPile", "弃牌堆", _deck.DiscardPile.Count);
		UpdatePile("CatalogButton", "本场锦囊总览", ResolveSelectedDeck().Count);
		N<Button>("EndTurnButton").TooltipText = RequiresHeroDeployment() ? "本回合必须先部署一名英雄" : "结束当前回合";
		_passiveGate.SetCards(_battle.Passives);
		Clear(_hand); foreach (var card in _deck.Hand) { var tile = _cardScene.Instantiate<CardTile>(); _hand.AddChild(tile); tile.Setup(card); tile.SetBattleCost(EffectiveCost(card)); tile.CardChosen += ChooseCard; _hand.RegisterCard(tile); }
		_hand.CallDeferred(HandFan.MethodName.ArrangeCards, false); RefreshEnemyHand(); RefreshSelection(); if (_battle.IsFinished) DisableAllBattleControls();
	}
	private void UpdatePile(string node, string label, int count)
	{
		var button = N<Button>(node);
		button.Text = $"{(node == "CatalogButton" ? "锦囊" : label)}   {count}";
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
	private void RefreshEnemyHand()
	{
		var row = N<HBoxContainer>("EnemyHand");
		Clear(row);
		row.CustomMinimumSize = new(0, _aiDeck.Hand.Count == 0 ? 0 : 48);
		row.GetParent().GetNode<Label>("EnemyCommander").Text = $"敌方手牌    {_aiDeck.Hand.Count}";
		foreach (var card in _aiDeck.Hand)
		{
			var tile = _cardScene.Instantiate<CardTile>();
			row.AddChild(tile);
			tile.Setup(card, true, true);
			tile.CustomMinimumSize = new(20, 32);
			tile.MouseFilter = MouseFilterEnum.Ignore;
		}
	}
	private static void Clear(Node node) { foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); } }
	private void RefreshSelection()
	{
		var preview = _playerDeployedThisTurn ? null : _pendingHero;
		var bonus = preview == null ? 0 : DeploymentHpBonus(preview);
		RefreshBookmark();
		RefreshBattleInfo();
		for (var i = 0; i < _allies.Count; i++)
		{
			_allies[i].SetSelected(i == _allyIndex);
			_allies[i].SetPlacementHint(preview, bonus);
		}
		for (var i = 0; i < _enemies.Count; i++) _enemies[i].SetSelected(i == _enemyIndex);
		foreach (var button in N<GridContainer>("HeroList").GetChildren().OfType<HeroReserveButton>())
		{
			button.SetSelected(button.Hero == preview);
			button.Modulate = preview != null && button.Hero != preview ? new Color(.72f,.77f,.82f) : Colors.White;
		}
	}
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
			: RequiresUnitTarget(card.Definition) && target != CardDefinition.TargetKind.Enemy;
		if (!validSide) { BattleHint = "该位置不是此锦囊的合法目标"; return; }
		ChooseCard(card);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (_pendingCard != card) return;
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
		if (errors.Count == 0) { BattleHint = $"{CardCatalog.V2ExpectedCount}张卡牌Lua脚本已重新加载并通过校验"; AddLog($"[color=77ee99]Lua热重载[/color] {CardCatalog.V2ExpectedCount}张卡牌脚本校验通过。"); }
		else { BattleHint = $"Lua热重载失败：{errors.Count}张脚本错误"; AddLog($"[color=ff6666]Lua热重载失败[/color]\n{string.Join("\n", errors)}"); }
	}
	private static string HeroIdentity(HeroDefinition h) => h.display_name.Trim() == h.character_number.ToString() ? h.character_number.ToString() : $"{h.character_number} · {h.display_name}";
	private void TestModeToggled(bool enabled) { N<Button>("OpenTestEditor").Disabled = !enabled; BattleHint = enabled ? "测试模式已开启：可修改本次运行数值" : "正常模式"; }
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
