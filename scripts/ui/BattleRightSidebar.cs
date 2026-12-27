using Godot;
using System;

public partial class BattleRightSidebar : Control
{
	public enum RightPanelMode { CommanderOverview, CardDetail, HeroDetail, EnemyDetail }

	public RightPanelMode Mode { get; private set; } = RightPanelMode.CommanderOverview;
	public bool ShowingDetail => Mode != RightPanelMode.CommanderOverview;
	public Func<CardInstance, int>? EffectiveCost { get; set; }

	private Control _commanderOverview = null!, _piles = null!;
	private Control _detailView = null!;
	private Label _detailTitle = null!;
	private RichTextLabel _detailText = null!;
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
		_detailText.AddThemeConstantOverride("line_separation", 2);
		_detailText.AddThemeConstantOverride("paragraph_separation", 3);
		_detailText.AddThemeFontSizeOverride("normal_font_size", 16);
		_detailText.AddThemeFontSizeOverride("bold_font_size", 16);
		_detailText.AddThemeColorOverride("default_color", new Color("f2eee3"));
		_detailTitle.AddThemeColorOverride("font_color", BattleDecoration.Ally);
		GetNode<Button>("%CloseDetailButton").Pressed += ShowCommanderOverview;
		ShowCommanderOverview();
	}

	public void ShowCommanderOverview()
	{
		_card = null;
		_unit = null;
		SetProcess(false);
		Mode = RightPanelMode.CommanderOverview;
		_commanderOverview.Visible = true;
		_detailView.Visible = false;
		_piles.Visible = true;
	}

	public void ShowCard(CardInstance card)
	{
		_card = card;
		_unit = null;
		ShowDetail(RightPanelMode.CardDetail);
	}

	public void ShowUnit(UnitState unit, bool enemy)
	{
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
			_detailTitle.Text = BattleReadout.MayRead(card) ? card.Definition.display_name : "未公开";
			var cost = card.OwnerId == "player" && card.Zone == CardInstance.ZoneKind.Hand ? EffectiveCost?.Invoke(card) : null;
			text = BattleReadout.Card(card, cost);
		}
		else if (_unit is { } unit)
		{
			_detailTitle.Text = unit.Name;
			text = BattleReadout.Unit(unit, Mode == RightPanelMode.EnemyDetail);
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
