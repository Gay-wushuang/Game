using Godot;
using System;

public partial class BattleRightSidebar : Control
{
	public enum RightPanelMode { CommanderOverview, CardDetail, HeroDetail, EnemyDetail }

	public RightPanelMode Mode { get; private set; } = RightPanelMode.CommanderOverview;
	public bool ShowingDetail => Mode != RightPanelMode.CommanderOverview;
	public Func<CardInstance, int>? EffectiveCost { get; set; }
	public Func<bool>? HasPriestLeader { get; set; }
	public Func<int>? CurrentRound { get; set; }
	public Func<bool, bool>? HeroActionsRestricted { get; set; }

	private Control _commanderOverview = null!, _piles = null!;
	private Control _detailView = null!;
	private Label _detailTitle = null!;
	private RichTextLabel _detailText = null!;
	private Button _toggleRules = null!;
	private bool _fullRules;
	private string _preview = "";

	private CardInstance? _card;
	private UnitState? _unit;
	private double _elapsed;

	public override void _Ready()
	{
		_commanderOverview = GetNode<Control>("%CommanderOverview");
		_detailView = GetNode<Control>("%DetailView");
		_piles = GetNode<Control>("%Piles");
		var ink = BattleDecoration.Panel(new Color(BattleDecoration.Ink, .94f), 0);
		ink.BorderWidthLeft = 5;
		ink.ShadowColor = new Color(BattleDecoration.Ink, .5f);
		ink.ShadowOffset = new(5,5);
		ink.ShadowSize = 2;
		ink.CornerRadiusTopRight = 14;
		ink.BorderColor = BattleDecoration.Ally;
		_detailView.AddThemeStyleboxOverride("panel", ink);
		var counter = BattleDecoration.Panel(new Color(BattleDecoration.Ink, .84f), 8);
		counter.Skew = new Vector2(-.16f,0);
		counter.BorderWidthLeft = 4;
		counter.BorderColor = BattleDecoration.Foe;
		_commanderOverview.AddThemeStyleboxOverride("panel", counter);
		_commanderOverview.GetNode<Label>("CommanderContent/EnemyCommander")
			.AddThemeColorOverride("font_color", BattleDecoration.Foe);
		_detailTitle = GetNode<Label>("%DetailTitle");
		_detailText = GetNode<RichTextLabel>("%DetailText");
		_detailText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_detailText.AddThemeConstantOverride("line_separation", 3);
		_detailText.AddThemeConstantOverride("paragraph_separation", 5);
		_detailText.AddThemeFontSizeOverride("normal_font_size", 18);
		_detailText.AddThemeFontSizeOverride("bold_font_size", 18);
		_detailText.AddThemeColorOverride("default_color", AcademyStyle.Paper);
		_detailTitle.AddThemeFontSizeOverride("font_size", 21);
		_detailTitle.AddThemeColorOverride("font_color", BattleDecoration.Ally);
		var close = GetNode<Button>("%CloseDetailButton");
		close.Text = "";
		BattleDecoration.ButtonStyle(close, "close");
		var header = close.GetParent<HBoxContainer>();
		_toggleRules = new Button {
			Name = "ToggleCardRules", Text = "完整规则", FocusMode = FocusModeEnum.None,
			CustomMinimumSize = new(84, 36), Visible = false
		};
		AcademyStyle.Button(_toggleRules, compact: true, hud: true, accent: AcademyStyle.Gold);
		_toggleRules.AddThemeFontSizeOverride("font_size", 17);
		header.AddChild(_toggleRules);
		header.MoveChild(_toggleRules, close.GetIndex());
		_toggleRules.Pressed += ToggleRules;
		close.Pressed += ShowCommanderOverview;
		ShowCommanderOverview();
	}

	private void ToggleRules()
	{
		if (_card == null || !BattleReadout.MayRead(_card)) return;
		_fullRules = !_fullRules;
		RefreshDetail();
		_detailText.ScrollToLine(0);
	}

	private bool _compactOverview;
	private bool _hideEnemyHand;

	internal void SetCompactOverview(bool compact, bool hideEnemyHand)
	{
		if (_compactOverview == compact && _hideEnemyHand == hideEnemyHand) return;
		_compactOverview = compact;
		_hideEnemyHand = hideEnemyHand;
		_commanderOverview.Visible = !compact && !hideEnemyHand;
		_piles.Visible = !compact && !ShowingDetail;
	}

	public void ShowCommanderOverview()
	{
		_card = null;
		_unit = null;
		_fullRules = false;
		_toggleRules.Visible = false;
		SetProcess(false);
		Mode = RightPanelMode.CommanderOverview;
		_commanderOverview.Visible = !_compactOverview && !_hideEnemyHand;
		_detailView.Visible = false;
		_piles.Visible = !_compactOverview;
	}

	public void ShowCard(CardInstance card)
	{
		_preview = "";
		_fullRules = false;
		_card = card;
		_unit = null;
		ShowDetail(RightPanelMode.CardDetail);
	}

	public void ShowPreview(CardInstance card, string target, string result)
	{
		if (_card != card || card.OwnerId != "player" || card.Zone != CardInstance.ZoneKind.Hand) return;
		_preview = string.IsNullOrWhiteSpace(target) ? result : $"{target}　{result}";
		RefreshDetail();
		_detailText.ScrollToLine(0);
	}

	public void ShowUnit(UnitState unit, bool enemy)
	{
		_toggleRules.Visible = false;
		_fullRules = false;
		_card = null;
		_unit = unit;
		ShowDetail(enemy ? RightPanelMode.EnemyDetail : RightPanelMode.HeroDetail);
	}

	public override void _Process(double delta)
	{
		_elapsed += delta;
		if (_elapsed < .2 || !_detailView.IsVisibleInTree()) return;
		_elapsed = 0;
		RefreshDetail();
	}

	private void RefreshDetail()
	{
		string text;
		if (_card is { } card)
		{
			bool visible = BattleReadout.MayRead(card);
			_toggleRules.Visible = visible;
			_toggleRules.Text = _fullRules ? "返回要点" : "完整规则";
			_detailTitle.Text = visible ? card.Definition.display_name : "未公开";
			var cost = card.OwnerId == "player" && card.Zone == CardInstance.ZoneKind.Hand ? EffectiveCost?.Invoke(card) : null;
			text = BattleReadout.Card(card, cost, _fullRules, cost.HasValue ? _preview : "");
		}
		else if (_unit is { } unit)
		{
			_detailTitle.Text = unit.Name;
			text = BattleReadout.Unit(unit, Mode == RightPanelMode.EnemyDetail, HasPriestLeader?.Invoke() == true,
				HeroActionsRestricted?.Invoke(Mode == RightPanelMode.EnemyDetail) == true, CurrentRound?.Invoke() ?? 1);
		}
		else return;
		// 同一选择在结算中更新数据时，不重复排版，也不把玩家翻到的说明卷回顶部。
		if (_detailText.Text == text) return;
		var scroll = _detailText.GetVScrollBar();
		var offset = scroll.Value;
		_detailText.Text = text;
		scroll.Value = offset;
	}

	private void ShowDetail(RightPanelMode mode)
	{
		Mode = mode;
		_elapsed = 0;
		SetProcess(true);
		_detailTitle.AddThemeColorOverride("font_color", mode == RightPanelMode.EnemyDetail ? BattleDecoration.Foe : BattleDecoration.Ally);
		RefreshDetail();
		// 下角的说明和牌堆互斥，敌方最后一格仍可完整点击。
		_piles.Visible = false;
		_detailView.Visible = true;
		_detailText.ScrollToLine(0);
	}
}
