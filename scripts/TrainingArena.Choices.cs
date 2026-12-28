using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	private int _cardChoiceMin;
	private Label _choiceHint = null!, _choiceAction = null!, _choiceTitle = null!, _choiceMeta = null!, _choiceState = null!;
	private RichTextLabel _choiceRules = null!;
	private readonly List<(string Title, string Meta, string Rules)> _choiceDetails = [];
	private int _choicePreview = -1;
	private UnitSlot? _buffDonor;

	private void ClearCardPreviews()
	{
		foreach (var tile in _hand.GetChildren().OfType<CardTile>())
		{
			tile.ClearActionPreview();
			tile.SetBattleCost(EffectivePlayerCost(tile.Card, null));
		}
	}

	private static Label ChoiceLabel(int size, Color color)
	{
		var label = new Label();
		label.AddThemeColorOverride("font_color", color);
		label.AddThemeFontSizeOverride("font_size", size);
		return label;
	}

	private void BuildCardChoiceDialog()
	{
		_cardChoiceDialog = new AcceptDialog { Title = "选择卡牌", MinSize = new(760, 410), OkButtonText = "确认" };
		AddChild(_cardChoiceDialog);
		var column = new VBoxContainer();
		column.AddThemeConstantOverride("separation", 16);
		_cardChoiceDialog.AddChild(column);

		var heading = new HBoxContainer();
		column.AddChild(heading);
		_choiceAction = ChoiceLabel(27, AcademyStyle.Paper);
		_choiceAction.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		heading.AddChild(_choiceAction);
		var help = ChoiceLabel(19, AcademyStyle.Muted);
		help.Text = "点击选择，再点取消";
		heading.AddChild(help);

		var panes = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
		panes.AddThemeConstantOverride("separation", 16);
		column.AddChild(panes);
		_cardChoiceList = new ItemList
		{
			SelectMode = ItemList.SelectModeEnum.Toggle, CustomMinimumSize = new(290, 160),
			SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = .72f,
			MouseDefaultCursorShape = CursorShape.PointingHand
		};
		StyleChoiceList(_cardChoiceList);
		_cardChoiceList.TextureFilter = TextureFilterEnum.Nearest;
		_cardChoiceList.AddThemeConstantOverride("icon_margin", 14);
		_cardChoiceList.AddThemeFontSizeOverride("font_size", 23);
		_cardChoiceList.AddThemeConstantOverride("v_separation", 18);
		_cardChoiceList.AddThemeColorOverride("font_hovered_color", AcademyStyle.Gold);
		_cardChoiceList.AddThemeStyleboxOverride("hovered", new StyleBoxFlat { BgColor = AcademyStyle.Hover });
		panes.AddChild(_cardChoiceList);

		var details = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		var panel = AcademyStyle.Panel(inner: true, inset: 18);
		panel.BorderColor = AcademyStyle.Mint;
		details.AddThemeStyleboxOverride("panel", panel);
		panes.AddChild(details);
		var body = new VBoxContainer();
		body.AddThemeConstantOverride("separation", 10);
		details.AddChild(body);
		var titleRow = new HBoxContainer();
		body.AddChild(titleRow);
		_choiceTitle = ChoiceLabel(28, AcademyStyle.Paper);
		_choiceTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_choiceTitle.ClipText = true;
		_choiceTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		titleRow.AddChild(_choiceTitle);
		_choiceState = ChoiceLabel(19, AcademyStyle.Mint);
		titleRow.AddChild(_choiceState);
		_choiceMeta = ChoiceLabel(21, AcademyStyle.Gold);
		_choiceMeta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_choiceMeta.MaxLinesVisible = 2;
		body.AddChild(_choiceMeta);
		body.AddChild(new ColorRect { Color = new Color(AcademyStyle.Muted, .35f), CustomMinimumSize = new(0, 2) });
		_choiceRules = new RichTextLabel
		{
			BbcodeEnabled = true, AutowrapMode = TextServer.AutowrapMode.WordSmart,
			ScrollActive = true, FitContent = false, SizeFlagsVertical = SizeFlags.ExpandFill
		};
		_choiceRules.AddThemeColorOverride("default_color", AcademyStyle.Paper);
		_choiceRules.AddThemeFontSizeOverride("normal_font_size", 21);
		_choiceRules.AddThemeFontSizeOverride("bold_font_size", 21);
		_choiceRules.AddThemeConstantOverride("line_separation", 5);
		_choiceRules.AddThemeConstantOverride("paragraph_separation", 8);
		body.AddChild(_choiceRules);

		_choiceHint = ChoiceLabel(23, AcademyStyle.Gold);
		_choiceHint.HorizontalAlignment = HorizontalAlignment.Center;
		column.AddChild(_choiceHint);
		var cancel = _cardChoiceDialog.AddCancelButton("取消");
		cancel.Shortcut = new Shortcut { Events = [new InputEventKey { Keycode = Key.Escape }] };
		_cardChoiceDialog.Confirmed += ConfirmCardChoices;
		_cardChoiceDialog.Canceled += () => CancelSelection();
		_cardChoiceList.MultiSelected += (index, _) =>
		{
			PreviewChoice((int)index);
			UpdateChoiceHint();
		};
		_cardChoiceList.GuiInput += input =>
		{
			if (input is not InputEventMouseMotion motion) return;
			int index = _cardChoiceList.GetItemAtPosition(motion.Position, true);
			if (index != _choicePreview) PreviewChoice(index);
		};
	}

	private void AddChoice(string key, string caption, string title, string meta, string rules, CardDefinition? definition = null)
	{
		Texture2D? icon = null;
		if (definition != null)
		{
			var path = $"res://assets/art/cards/{CardVisual.ArtKey(definition)}/illustration.png";
			icon = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : definition.artwork;
		}
		var index = _cardChoiceList.AddItem(caption, icon);
		_cardChoiceList.SetItemMetadata(index, key);
		_cardChoiceList.SetItemTooltipEnabled(index, false);
		_choiceDetails.Add((title, meta, rules));
	}

	private void PreviewChoice(int index)
	{
		if (index < 0 || index >= _choiceDetails.Count) return;
		bool selected = _cardChoiceList.IsSelected(index);
		_choiceState.Text = selected ? "已选" : "未选";
		_choiceState.AddThemeColorOverride("font_color", selected ? AcademyStyle.Mint : AcademyStyle.Muted);
		if (index == _choicePreview) return;
		_choicePreview = index;
		var item = _choiceDetails[index];
		_choiceTitle.Text = item.Title;
		_choiceMeta.Text = item.Meta;
		_choiceRules.Text = string.Join("\n", item.Rules.Split('\n').Select(ChoiceRuleLine));
		_choiceRules.ScrollToLine(0);
	}

	private static string ChoiceRuleLine(string line)
	{
		int split = line.IndexOf('　');
		if (split < 0) return BattleReadout.Escape(line);
		var label = line[..split];
		var color = label switch
		{
			"代价" or "支付" or "风险" or "限制" => AcademyStyle.Coral,
			"触发" or "目标" or "条件" or "时机" or "选择" or "选牌" or "使用者" => AcademyStyle.Gold,
			"持续" or "叠加" or "冷却" or "去向" or "特例" => AcademyStyle.Muted,
			_ => AcademyStyle.Mint
		};
		return $"[color=#{color.ToHtml(false)}][b]{BattleReadout.Escape(label)}[/b][/color]{BattleReadout.Escape(line[split..])}";
	}

	private static void StyleChoiceList(ItemList list)
	{
		list.AddThemeStyleboxOverride("panel", AcademyStyle.Panel(inner: true, inset: 12));
		list.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		list.AddThemeColorOverride("font_color", AcademyStyle.Paper);
		list.AddThemeColorOverride("font_selected_color", AcademyStyle.Ink);
		list.AddThemeColorOverride("font_hovered_selected_color", AcademyStyle.Ink);
		list.AddThemeConstantOverride("v_separation", 14);
		list.AddThemeFontSizeOverride("font_size", 21);
		foreach (var state in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" })
			list.AddThemeStyleboxOverride(state, new StyleBoxFlat { BgColor = AcademyStyle.Mint });
	}

	private void UpdateChoiceHint()
	{
		var selected = _cardChoiceList.GetSelectedItems();
		int count = selected.Length;
		var unit = _buffDonor == null ? "张" : "项";
		string guidance;
		bool valid = count >= _cardChoiceMin && count <= _cardChoiceMax;
		if (count < _cardChoiceMin) guidance = $"还需选 {_cardChoiceMin - count} {unit}";
		else if (count > _cardChoiceMax) guidance = $"请取消 {count - _cardChoiceMax} {unit}";
		else if (count < _cardChoiceMax) guidance = $"可以确认，也可再选 {_cardChoiceMax - count} {unit}";
		else guidance = "可以确认";
		if (valid && _pendingCard?.Definition.handler_key == "SELECT_FROM_PILES" && count > 1)
		{
			var ids = selected.Select(i => _cardChoiceList.GetItemMetadata(i).AsString()).ToHashSet();
			var cards = _deck.DrawPile.Concat(_deck.DiscardPile).Where(c => ids.Contains(c.InstanceId));
			if (cards.DistinctBy(c => c.Definition.id).Count() != count)
			{
				valid = false;
				guidance = "牌名重复，请取消其中一张";
			}
		}
		_choiceHint.Text = $"已选 {count} {unit}　{guidance}";
		_choiceHint.AddThemeColorOverride("font_color", valid ? AcademyStyle.Mint :
			count < _cardChoiceMin ? AcademyStyle.Gold : AcademyStyle.Coral);
		_cardChoiceDialog.GetOkButton().Disabled = !valid;
	}

	private void AddBuffChoices(UnitState donor)
	{
		var recipient = _allies.Select(s => s.Unit).OfType<UnitState>().Where(CardApi.Eligible).MaxBy(u => u.Attack);
		var meta = $"敌方 {donor.Name} → 我方 {recipient?.Name}";
		int Value(string key) => donor.RuntimeInts.GetValueOrDefault(key);
		foreach (var key in ExpansionActiveEffects.TransferableBuffs(donor))
		{
			var (name, bonus, effect) = key switch
			{
				"charge_stacks" => ("蓄力", "charge_bonus", $"剩余　{Value("charge_stacks")} 层，耗尽时追加一次普攻"),
				"stealth" => ("潜行", "stealth_bonus", "持续　本回合内普攻不触发伏牌和反伤"),
				"breaker_bonus" => ("破局者", "breaker_bonus", Value("breaker_rounds") > 0
					? $"持续　剩余 {Value("breaker_rounds")} 轮" : "持续　至本回合结束"),
				"final_defense_turns" => ("最终防线", "final_defense_bonus", $"持续　免疫反伤，剩余 {Value("final_defense_turns")} 回合"),
				_ => throw new ArgumentOutOfRangeException(nameof(key))
			};
			AddChoice(key, name, name, meta, $"增益　攻击 +{Value(bonus)}\n{effect}\n叠加　替换已有的同名增益");
		}
	}

	private void PopupCardChoices()
	{
		int height = Math.Clamp(228 + _cardChoiceList.ItemCount * (_buffDonor == null ? 78 : 46), 466, 690);
		var available = (Vector2I)GetViewport().GetVisibleRect().Size - new Vector2I(48, 88);
		var size = new Vector2I(1000, height).Min(available).Max(_cardChoiceDialog.MinSize);
		_cardChoiceDialog.PopupCenteredClamped(size, .9f);
		_cardChoiceList.GrabFocus();
	}

	private static bool UsesCompositeSelection(CardDefinition definition) => definition.target_kind is
		CardDefinition.TargetKind.SelectCardsAndEnemies or CardDefinition.TargetKind.SelectOpponentDiscard or CardDefinition.TargetKind.SelectOpponentHand;

	private void BeginCompositeSelection(CardInstance card, UnitSlot? source, UnitSlot? donor = null)
	{
		_cardSelection = new() { CardInstanceId = card.InstanceId, OwnerId = "player", Phase = "CARDS", SourceSlot = source?.SlotIndex ?? -1 };
		_buffDonor = donor;
		_cardChoiceList.Clear();
		_cardChoiceList.FixedIconSize = donor == null ? new Vector2I(58, 58) : Vector2I.Zero;
		_choiceDetails.Clear();
		_choicePreview = -1;
		_cardChoiceMin = 1;
		int star = source?.Unit?.Star ?? 1;
		IEnumerable<CardInstance> pool = [];
		string verb, confirm;
		switch (card.Definition.handler_key)
		{
			case "DISCARD_DRAW_AP":
				verb = "弃掉手牌";
				confirm = "确认弃置";
				pool = _deck.Hand.Where(c => c != card);
				_cardChoiceMax = _cardChoiceMin = Math.Min(Param(card.Definition, "discard_up_to", 3), _deck.Hand.Count - 1);
				break;
			case "SELECT_FROM_PILES":
				verb = "选择牌名不同的锦囊";
				confirm = "加入手牌";
				pool = _deck.DrawPile.Concat(_deck.DiscardPile);
				_cardChoiceMax = Math.Min(Param(card.Definition, "count", 2), DeckState.HandLimit - _deck.Hand.Count + 1);
				break;
			case "BURN_BOOKS":
				verb = "选择要放逐的弃牌";
				confirm = "下一步选目标";
				pool = _deck.DiscardPile;
				_cardChoiceMax = 3;
				break;
			case "STEAL_DAYLIGHT":
				verb = "复制敌方弃牌";
				confirm = "确认复制";
				pool = _aiDeck.DiscardPile.TakeLast(3).Reverse();
				_cardChoiceMax = star >= 5 ? 3 : star >= 4 ? 2 : 1;
				break;
			case "UNDERMINE":
				verb = "弃置敌方手牌";
				confirm = "确认弃置";
				pool = _aiDeck.Hand;
				_cardChoiceMax = ExpansionActiveEffects.UndermineCount(star);
				break;
			case "GRAFT_BUFF" when donor?.Unit is { } unit:
				verb = "转移敌方增益";
				confirm = "确认转移";
				_cardChoiceMax = star >= 4 ? 2 : 1;
				AddBuffChoices(unit);
				break;
			default: throw new InvalidOperationException(card.Definition.handler_key);
		}
		foreach (var candidate in pool)
		{
			// 只展示本次效果允许查看的候选牌，列表元数据始终保留实例 ID。
			string name = candidate.Definition.display_name;
			string type = candidate.Definition.card_kind == CardDefinition.CardKind.Active ? "主动锦囊" : "伏牌";
			bool copying = card.Definition.handler_key == "STEAL_DAYLIGHT";
			string zone = card.Definition.handler_key switch
			{
				"SELECT_FROM_PILES" => _deck.DrawPile.Contains(candidate) ? "抽牌堆" : "弃牌堆",
				"BURN_BOOKS" => "我方弃牌堆",
				"STEAL_DAYLIGHT" => "敌方弃牌堆",
				"UNDERMINE" => "敌方手牌",
				_ => "我方手牌"
			};
			var caption = card.Definition.handler_key == "SELECT_FROM_PILES" ? $"{zone}　{name}" : $"{name}　{type}";
			var price = copying ? "副本 0 费" : $"行动点 {CardTile.CostText(candidate)}";
			var rules = CardRuleLayout.Summary(candidate.Definition);
			if (copying || candidate.IsTemporaryCopy || candidate.ExileAtTurnEnd)
			{
				var expiry = copying || candidate.ExileAtTurnEnd ? "用后或回合结束时放逐" : "用后放逐";
				rules = string.Join("\n", rules.Split('\n').Where(line => !line.StartsWith("去向　")).Append($"副本　{expiry}"));
			}
			AddChoice(candidate.InstanceId, caption, name, $"{type}　{price}　{zone}", rules, candidate.Definition);
		}
		_cardChoiceMax = Math.Min(_cardChoiceMax, _cardChoiceList.ItemCount);
		if (_cardChoiceMax == 0)
		{
			BattleHint = donor == null ? "没有可选择的卡牌" : "目标没有可转移的状态";
			_cardSelection = null;
			return;
		}
		var range = _cardChoiceMin == _cardChoiceMax ? $"{_cardChoiceMax}" : $"{_cardChoiceMin} 至 {_cardChoiceMax}";
		_cardChoiceDialog.Title = card.Definition.display_name;
		_cardChoiceDialog.OkButtonText = confirm;
		_choiceAction.Text = card.Definition.handler_key == "DISCARD_DRAW_AP"
			? $"弃掉 {range} 张，抽 {Param(card.Definition, "draw", 2)} 张，获得 {Param(card.Definition, "ap_gain", 2)} 点行动点"
			: $"{verb}　{range} {(donor == null ? "张" : "项")}";
		_cardChoiceList.GetVScrollBar().Value = 0;
		PreviewChoice(0);
		UpdateChoiceHint();
		PopupCardChoices();
	}

	private async void ConfirmCardChoices()
	{
		if (BattleInputLocked || _cardSelection == null || _pendingCard is not { } card) return;
		UpdateChoiceHint();
		if (_cardChoiceDialog.GetOkButton().Disabled)
		{
			PopupCardChoices();
			return;
		}
		var chosen = _cardChoiceList.GetSelectedItems();
		_cardSelection.SelectedCardIds.Clear();
		foreach (var index in chosen) _cardSelection.SelectedCardIds.Add(_cardChoiceList.GetItemMetadata(index).AsString());
		if (card.Definition.target_kind == CardDefinition.TargetKind.SelectCardsAndEnemies)
		{
			_cardSelection.Phase = "TARGETS";
			_pendingCardTarget = -4;
			BattleHint = $"请依次选择 {chosen.Length} 个敌方目标";
			return;
		}
		_cardSelection.IsComplete = true;
		_cardSelection.Phase = "COMPLETE";
		var source = _cardSelection.SourceSlot >= 0 ? _allies[_cardSelection.SourceSlot].Unit : null;
		var target = _buffDonor?.Unit ?? source;
		await RunBattleAction(() => ResolveActiveCard(card, source, target, false));
	}

	// 已触发的强制选择不再撤销出牌。关闭窗口时执行当前高亮选项。
	private async Task<int> AskPick(string title, string[] labels)
	{
		if (labels.Length <= 1) return 0;
		var picker = new AcceptDialog { Title = title, OkButtonText = "确认", MinSize = new(440, 310) };
		var list = new ItemList { CustomMinimumSize = new(400, 240) };
		AddChild(picker);
		picker.AddChild(list);
		StyleChoiceList(list);
		AcademyStyle.Dialog(picker);
		foreach (var label in labels) list.AddItem(label);
		list.Select(0);
		var choice = new TaskCompletionSource<int>();
		void SelectCurrent() => choice.TrySetResult(list.GetSelectedItems().FirstOrDefault());
		picker.Confirmed += SelectCurrent;
		picker.Canceled += SelectCurrent;
		picker.PopupCentered();
		var index = await choice.Task;
		picker.QueueFree();
		return index;
	}
}
