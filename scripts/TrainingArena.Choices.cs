using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	private int _cardChoiceMin;
	private Label _choiceHint = null!;
	private UnitSlot? _buffDonor;

	private void ClearCardPreviews()
	{
		foreach (var tile in _hand.GetChildren().OfType<CardTile>())
		{
			tile.ClearActionPreview();
			tile.SetBattleCost(EffectivePlayerCost(tile.Card, null));
		}
	}

	private void BuildCardChoiceDialog()
	{
		_cardChoiceDialog = new AcceptDialog { Title = "选择卡牌", MinSize = new(520, 310), OkButtonText = "确认" };
		AddChild(_cardChoiceDialog);
		var column = new VBoxContainer();
		column.AddThemeConstantOverride("separation", 14);
		_cardChoiceDialog.AddChild(column);
		_choiceHint = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_choiceHint.AddThemeColorOverride("font_color", AcademyStyle.Gold);
		_choiceHint.AddThemeFontSizeOverride("font_size", 20);
		column.AddChild(_choiceHint);
		_cardChoiceList = new ItemList
		{
			SelectMode = ItemList.SelectModeEnum.Toggle, CustomMinimumSize = new(470, 146),
			SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
		};
		StyleChoiceList(_cardChoiceList);
		column.AddChild(_cardChoiceList);
		var cancel = _cardChoiceDialog.AddCancelButton("取消");
		cancel.Shortcut = new Shortcut { Events = [new InputEventKey { Keycode = Key.Escape }] };
		_cardChoiceDialog.Confirmed += ConfirmCardChoices;
		_cardChoiceDialog.Canceled += () => CancelSelection();
		_cardChoiceList.MultiSelected += (_, _) => UpdateChoiceHint();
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
		if (_pendingCard?.Definition.handler_key == "SELECT_FROM_PILES" && count > 1)
		{
			var ids = selected.Select(i => _cardChoiceList.GetItemMetadata(i).AsString()).ToHashSet();
			if (_deck.DrawPile.Concat(_deck.DiscardPile).Where(c => ids.Contains(c.InstanceId)).DistinctBy(c => c.Definition.id).Count() != count)
			{
				_choiceHint.Text = "侦查需要不同牌名，请取消其中一张同名牌";
				_cardChoiceDialog.GetOkButton().Disabled = true;
				return;
			}
		}
		var range = _cardChoiceMin == _cardChoiceMax ? $"{_cardChoiceMax}" : $"{_cardChoiceMin} 至 {_cardChoiceMax}";
		_choiceHint.Text = $"点击选择 {range} 项　已选 {count} 项　再次点击可取消";
		_cardChoiceDialog.GetOkButton().Disabled = count < _cardChoiceMin || count > _cardChoiceMax;
	}

	private static bool UsesCompositeSelection(CardDefinition definition) => definition.target_kind is
		CardDefinition.TargetKind.SelectCardsAndEnemies or CardDefinition.TargetKind.SelectOpponentDiscard or CardDefinition.TargetKind.SelectOpponentHand;

	private void BeginCompositeSelection(CardInstance card, UnitSlot? source, UnitSlot? donor = null)
	{
		_cardSelection = new() { CardInstanceId = card.InstanceId, OwnerId = "player", Phase = "CARDS", SourceSlot = source?.SlotIndex ?? -1 };
		_buffDonor = donor;
		_cardChoiceList.Clear();
		_cardChoiceMin = 1;
		int star = source?.Unit?.Star ?? 1;
		IEnumerable<CardInstance> pool = [];
		var verb = "选择";
		switch (card.Definition.handler_key)
		{
			case "DISCARD_DRAW_AP":
				verb = "弃置其他手牌";
				pool = _deck.Hand.Where(c => c != card);
				_cardChoiceMax = _cardChoiceMin = Math.Min(Param(card.Definition, "discard_up_to", 3), _deck.Hand.Count - 1);
				break;
			case "SELECT_FROM_PILES":
				verb = "获得不同牌名的锦囊";
				pool = _deck.DrawPile.Concat(_deck.DiscardPile);
				_cardChoiceMax = Math.Min(Param(card.Definition, "count", 2), DeckState.HandLimit - _deck.Hand.Count + 1);
				break;
			case "BURN_BOOKS":
				verb = "选择弃牌，再依次指定目标";
				pool = _deck.DiscardPile;
				_cardChoiceMax = 3;
				break;
			case "STEAL_DAYLIGHT":
				verb = "复制敌方弃牌";
				pool = _aiDeck.DiscardPile.TakeLast(3).Reverse();
				_cardChoiceMax = star >= 5 ? 3 : star >= 4 ? 2 : 1;
				break;
			case "UNDERMINE":
				verb = "弃置敌方手牌";
				pool = _aiDeck.Hand;
				_cardChoiceMax = star >= 3 ? 2 : 1;
				break;
			case "GRAFT_BUFF" when donor?.Unit is { } unit:
				verb = "转移正面状态";
				_cardChoiceMax = star >= 4 ? 2 : 1;
				foreach (var key in ExpansionActiveEffects.TransferableBuffs(unit))
				{
					var label = key switch { "charge_stacks" => "蓄势", "stealth" => "潜行", "breaker_bonus" => "破局", _ => "最终防御" };
					_cardChoiceList.SetItemMetadata(_cardChoiceList.AddItem(label), key);
				}
				break;
			default: throw new InvalidOperationException(card.Definition.handler_key);
		}
		foreach (var candidate in pool)
		{
			var zone = card.Definition.handler_key == "SELECT_FROM_PILES"
				? (_deck.DrawPile.Contains(candidate) ? "抽牌堆　" : "弃牌堆　") : "";
			string type = candidate.Definition.card_kind == CardDefinition.CardKind.Active ? "主动" : "伏牌";
			var index = _cardChoiceList.AddItem($"{zone}{type}　{CardTile.CostText(candidate)} AP　{candidate.Definition.display_name}");
			var rules = CardRuleLayout.Read(candidate.Definition);
			_cardChoiceList.SetItemTooltip(index, string.Join("\n", rules.Select(p => $"{p.Label}　{CardRuleLayout.Wording(p, false)}")));
			_cardChoiceList.SetItemMetadata(index, candidate.InstanceId);
		}
		_cardChoiceMax = Math.Min(_cardChoiceMax, _cardChoiceList.ItemCount);
		if (_cardChoiceMax == 0)
		{
			BattleHint = donor == null ? "没有可选择的卡牌" : "目标没有可转移的状态";
			_cardSelection = null;
			return;
		}
		_cardChoiceDialog.Title = $"{card.Definition.display_name}　{verb}";
		UpdateChoiceHint();
		_cardChoiceDialog.PopupCentered(new(580, Math.Clamp(170 + _cardChoiceList.ItemCount * 44, 315, 670)));
		_cardChoiceList.GrabFocus();
	}

	private async void ConfirmCardChoices()
	{
		if (BattleInputLocked || _cardSelection == null || _pendingCard is not { } card) return;
		var chosen = _cardChoiceList.GetSelectedItems();
		if (chosen.Length < _cardChoiceMin || chosen.Length > _cardChoiceMax)
		{
			_cardChoiceDialog.PopupCenteredRatio(.48f);
			return;
		}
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
