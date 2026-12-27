using System;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
	// 预览只考虑公开战况。不得翻看伏牌、抽取随机数或改变选择事务。
	private static string HpChange(UnitState unit, int after) => $"HP {unit.Hp} → {Math.Clamp(after, 0, unit.MaxHp)}";
	private static string AttackChange(UnitState unit, int bonus) => $"攻 {unit.Attack} → {unit.Attack + bonus}";
	private static string HealChange(UnitState unit, float ratio) =>
		HpChange(unit, unit.Hp + CardApi.Round(unit.MaxHp * ratio));

	private static string DamageChange(UnitState unit, int amount, string tag = "NORMAL")
	{
		// 用独立的数值副本计算减伤、护盾、易伤和金蝉脱壳，绝不消耗场上的效果。
		var clone = new UnitState
		{
			Definition = unit.Definition, Hp = unit.Hp, MaxHp = unit.MaxHp,
			ShieldPoints = unit.ShieldPoints, DamageTakenMultiplier = unit.DamageTakenMultiplier
		};
		if (unit.RuntimeFlags.Contains("arena_training_armor")) clone.RuntimeFlags.Add("arena_training_armor");
		foreach (var key in new[] { "cicada_rounds", "cicada_heal_pct" })
			if (unit.RuntimeInts.TryGetValue(key, out int value)) clone.RuntimeInts[key] = value;
		bool direct = tag == "TRUE";
		var result = DamageResolution.Apply(new(null, clone, null, amount, tag, BypassShield: direct),
			direct ? amount : DamageResolution.ModifyNormalDamage(clone, amount));
		if (result.Cancelled) return $"替身回复至 {clone.Hp}";
		if (clone.Hp == unit.Hp && clone.ShieldPoints != unit.ShieldPoints)
			return $"盾 {unit.ShieldPoints} → {clone.ShieldPoints}";
		return HpChange(unit, clone.Hp);
	}

	private static void PreviewRow(IEnumerable<UnitSlot> row, Func<UnitState, string> project)
	{
		foreach (var slot in row)
			if (CardApi.Eligible(slot.Unit)) slot.SetActionPreview(project(slot.Unit!));
	}

	private void ClearUnitPreviews()
	{
		foreach (var slot in _allies.Concat(_enemies))
			if (slot.DisplayText.Length > 0) slot.ClearActionPreview();
	}

	private int PreviewHandCost(CardInstance card, UnitState? source, string target, string result)
	{
		int cost = EffectivePlayerCost(card, source);
		var tile = _hand.GetChildren().OfType<CardTile>().FirstOrDefault(t => t.Card == card);
		tile?.SetBattleCost(cost);
		tile?.SetActionPreview(target, result);
		return cost;
	}

	private string NoTargetPreview(CardInstance card)
	{
		var d = card.Definition;
		string text;
		switch (d.handler_key)
		{
			case "STEAL_TEMPORARY":
				text = _aiDeck.Hand.Count == 0 ? "敌方没有手牌" : $"随机复制敌方 {_aiDeck.Hand.Count} 张手牌中的 1 张，费用为 0";
				break;
			case "CANCEL_NEXT_ACTIVE":
				text = "抵消敌方下一张可反制的主动锦囊";
				break;
			case "DISCARD_DRAW_AP":
				int discard = Math.Min(_deck.Hand.Count(c => c != card), Param(d, "discard_up_to", 3));
				var payment = _battle.PreventsDiscard("player") ? "免弃牌" : $"弃 {discard} 张";
				text = $"{payment}，抽 {Param(d, "draw", 2)} 张，获得 {Param(d, "ap_gain", 2)} AP";
				break;
			case "CONSUME_AP_REFUND_NEXT":
				text = $"X = {_ap}，下回合初始 AP 设为 {_ap + Param(d, "next_turn_set_offset", 1)}";
				break;
			case "CONSUME_AP_DRAW_REFUND":
				int draws = Math.Max(0, _ap + Param(d, "draw_offset", -1));
				text = $"抽 {draws} 张，获得 {_ap + Param(d, "current_ap_gain_offset", 3)} AP，下回合 {Param(d, "next_turn_ap_delta", -2):+0;-0;0} AP";
				break;
			case "APPLY_GRUDGE":
				int stacks = Param(d, "stacks", 3);
				PreviewRow(_enemies, u => $"怨恨 {u.GrudgeStacks} → {u.GrudgeStacks + stacks}");
				text = $"敌方 {_enemies.Count(s => CardApi.Eligible(s.Unit))} 名英雄各加 {stacks} 层怨恨";
				break;
			case "SELECT_FROM_PILES":
				int distinct = _deck.DrawPile.Concat(_deck.DiscardPile).Select(c => c.Definition.id.ToString()).Distinct().Count();
				int count = Math.Min(Math.Min(distinct, Param(d, "count", 2)), DeckState.HandLimit - _deck.Hand.Count(c => c != card));
				text = count > 0 ? $"从抽牌堆和弃牌堆选至多 {count} 张不同牌" : "当前没有可加入手牌的卡";
				break;
			default:
				text = d.rules_text;
				break;
		}
		PreviewHandCost(card, null, "", text);
		return text;
	}

	private void PreviewCard(UnitSlot slot)
	{
		if (_pendingCard is not { } card || slot.Unit is not { } u) return;
		var d = card.Definition;
		ClearUnitPreviews();
		_pendingCardTarget = _allyIndex = slot.SlotIndex;
		_enemyIndex = -1;
		var pair = d.target_kind == CardDefinition.TargetKind.AllyEnemyPair;
		string action = pair ? "选择敌方英雄" : UsesCompositeSelection(d) ? "再点选牌" : "再点确认";
		string effect;
		string detail = "";
		switch (d.handler_key)
		{
			case "STAR_UP":
				effect = u.Star >= 6 ? "已达最高星级" : $"星级 {u.Star} → {Math.Min(6, u.Star + Param(d, "stars", 1))}";
				if (u.Star >= 6) action = "请换目标";
				break;
			case "HEAL_PERCENT":
				effect = HealChange(u, ParamFloat(d, "max_hp_ratio", .15f));
				break;
			case "APPLY_SHIELD":
				effect = $"盾 {u.ShieldPoints} → {u.ShieldPoints + CardApi.Round(u.MaxHp * ParamFloat(d, "max_hp_ratio", .2f))}";
				break;
			case "APPLY_DAMAGE_ATTACK_BUFF":
				effect = u.RuntimeInts.ContainsKey("shared_fate_bonus") ? "刷新同甘共苦"
					: AttackChange(u, CardApi.Round(u.Attack * ParamFloat(d, "attack_increase", .25f)));
				detail = $"本回合受到的普通伤害 +{CardApi.Round(100 * ParamFloat(d, "damage_taken_increase", .2f))}%";
				break;
			case "EXTRA_ATTACK_BUFF":
				effect = AttackChange(u, CardApi.Round(u.Attack * ParamFloat(d, "attack_increase", .1f)));
				detail = $"本回合可多攻击 {Param(d, "extra_attacks", 1)} 次";
				break;
			case "DESPERATE_GAMBIT":
				effect = u.Hp <= 1 ? "生命不足" : HpChange(u, u.Hp - SacrificeAmount(u));
				if (u.Hp <= 1) action = "请换使用者";
				break;
			case "CHAIN_SCHEME":
				effect = $"下张主动 −{(u.Star >= 4 ? 2 : 1)} AP";
				detail = u.Star >= 3 ? "可留至下个己方回合，原费用为 0 时抽 1 张" : "本回合有效，原费用为 0 时抽 1 张";
				break;
			case "GATHERING_FORCE":
				int stacks = Math.Max(u.Star >= 3 ? 3 : 2, u.RuntimeInts.GetValueOrDefault("charge_stacks"));
				effect = AttackChange(u, u.RuntimeInts.ContainsKey("charge_stacks") ? 0 : CardApi.Round(u.Attack * .2f));
				detail = $"获得 {stacks} 层蓄力，归零时追加普攻";
				break;
			case "GRAFT_BUFF":
				effect = $"可转移 {BuffLimit(u)} 个增益";
				break;
			case "BURN_BOOKS":
				effect = $"每张造成 {(u.Star >= 3 ? 8 : 5)} 伤害";
				if (_deck.DiscardPile.Count == 0) action = "没有可放逐的弃牌";
				else detail = $"可放逐 {Math.Min(3, _deck.DiscardPile.Count)} 张弃牌，逐张指定敌人";
				break;
			case "CICADA_ESCAPE":
				effect = $"致命时回 {CardApi.Round(u.MaxHp * (u.Star >= 4 ? .30f : .15f))} HP";
				detail = u.Star >= 5 ? "免疫一次致命伤害，触发前永久有效" : "两轮内免疫一次致命伤害";
				break;
			case "FLAME_MARK":
				effect = u.Star >= 3 ? "全体烈焰 +3" : "单体烈焰 +3";
				if (u.Star >= 3) PreviewRow(_enemies, FlameChange);
				break;
			case "MEND_BROKEN_MIRROR":
				int links = _allies.Concat(_enemies).Count(s => s.Unit is { LinkTurns: > 0 });
				effect = links > 0 ? "解除全部绑定" : "没有绑定";
				if (links > 0) detail = "每组各受 8 点伤害" + (u.Star >= 3 ? "，返还 1 AP" : "");
				else action = "暂不可用";
				break;
			case "HEAVENLY_REINFORCEMENT":
				var position = _allies.FirstOrDefault(s => s.Unit?.Alive != true);
				effect = position == null ? "没有空位" : $"增援至 {position.SlotIndex + 1} 号位";
				detail = "随机部署，2 轮后" + (u.Star >= 5 ? "保留 1 星" : u.Star >= 4 ? "降为 0 星" : "移出战场");
				break;
			case "BACKLASH_CURSE":
				int backlash = u.Star >= 4 ? 0 : u.Star >= 3 ? 4 : 8;
				PreviewRow(_enemies, enemy => DamageChange(enemy, 15));
				if (backlash > 0) PreviewRow(_allies, ally => DamageChange(ally, backlash));
				effect = backlash == 0 ? "免疫反噬" : DamageChange(u, backlash);
				detail = "敌方全体受 15 点伤害，" + (backlash == 0 ? "我方免伤" : $"我方各受 {backlash} 点");
				break;
			case "STEAL_DAYLIGHT":
				int copies = Math.Min(_aiDeck.DiscardPile.Count, u.Star >= 5 ? 3 : u.Star >= 4 ? 2 : 1);
				effect = copies > 0 ? $"可复制 {copies} 张" : "敌方没有弃牌";
				if (copies > 0) detail = $"从敌方弃牌堆顶复制至多 {copies} 张，费用为 0";
				else action = "暂不可用";
				break;
			case "RECUPERATE":
				float ratio = u.Star >= 3 ? .15f : .10f;
				PreviewRow(_allies, ally => HealChange(ally, ratio));
				effect = HealChange(u, ratio);
				detail = u.Star >= 4 ? "全体回复，仍可普攻" : "全体回复，本回合禁止普攻";
				break;
			case "COVERT_PASSAGE":
				string StealthChange(UnitState ally) => AttackChange(ally,
					ally.RuntimeFlags.Contains("stealth") ? 0 : CardApi.Round(ally.Attack * .3f));
				if (u.Star >= 4) PreviewRow(_allies, StealthChange);
				effect = StealthChange(u);
				detail = (u.Star >= 4 ? "全体潜行" : "潜行") + "，普攻跳过敌方伏牌和反伤";
				break;
			case "BREAKER":
				bool first = !_battle.RuntimeFlags.Contains("breaker_used:player");
				string BreakerChange(UnitState ally) => AttackChange(ally,
					ally.RuntimeInts.ContainsKey("breaker_bonus") ? 0 : first ? ally.Attack : CardApi.Round(ally.Attack * .5f));
				PreviewRow(_allies, BreakerChange);
				effect = BreakerChange(u);
				detail = first ? "全体攻击翻倍至回合结束" : "全体增益持续 2 轮，同名效果不叠加";
				break;
			case "UNDERMINE":
				effect = _aiDeck.Hand.Count > 0 ? $"可弃 {Math.Min(_aiDeck.Hand.Count, u.Star >= 3 ? 2 : 1)} 张" : "敌方没有手牌";
				if (_aiDeck.Hand.Count > 0) detail = $"查看敌方 {_aiDeck.Hand.Count} 张手牌并选择弃牌";
				else action = "暂不可用";
				break;
			default:
				effect = d.display_name;
				break;
		}
		slot.SetActionPreview(effect);
		int cost = PreviewHandCost(card, u, u.Name, detail == "" ? effect : $"{effect}；{detail}");
		BattleHint = $"{d.display_name}　{cost} AP　{(detail == "" ? effect : detail)}　{(cost > _ap ? "行动点不足" : action)}";
		RefreshSelection();
	}

	private static int SacrificeAmount(UnitState source) =>
		Math.Min(source.Hp - 1, CardApi.Round(source.Hp * (source.Star >= 3 ? .30f : .20f)));
	private static int BuffLimit(UnitState source) => source.Star >= 4 ? 2 : 1;
	private static string FlameChange(UnitState unit)
	{
		int before = unit.RuntimeInts.GetValueOrDefault("flame_marks");
		return $"烈焰 {before} → {Math.Min(5, before + 3)}";
	}

	private void PreviewEnemyCard(UnitSlot slot)
	{
		if (_pendingCard is not { } card || slot.Unit is not { } unit || !CardApi.Eligible(unit)) return;
		var d = card.Definition;
		var source = NeedsSource(d) && _allyIndex >= 0 ? _allies[_allyIndex].Unit : null;
		if (NeedsSource(d) && !CardApi.Eligible(source)) { BattleHint = "请先选择我方英雄"; return; }
		foreach (var other in _enemies) other.ClearActionPreview();
		_enemyIndex = slot.SlotIndex;
		string effect;
		string detail;
		string action = "再点确认";
		switch (d.handler_key)
		{
			case "DEAL_DAMAGE":
				effect = DamageChange(unit, Param(d, "damage", 25));
				detail = "普通伤害";
				break;
			case "SILENCE":
				effect = $"沉默 {Param(d, "rounds", 2)} 轮";
				detail = "立即禁用技能，仍可普攻";
				break;
			case "TRUE_DAMAGE":
				effect = DamageChange(unit, CardApi.Round(unit.MaxHp * ParamFloat(d, "max_hp_ratio", .4f)), "TRUE");
				detail = "真伤，穿透护盾";
				break;
			case "DESPERATE_GAMBIT":
				if (source!.Hp <= 1) { _enemyIndex = -1; BattleHint = "使用者生命不足，请换一名我方英雄"; return; }
				int paid = SacrificeAmount(source!);
				effect = DamageChange(unit, CardApi.Round(paid * (source!.Star >= 3 ? 2.5f : 2f)));
				detail = $"己方消耗 {paid} HP";
				break;
			case "GRAFT_BUFF":
				int count = Math.Min(BuffLimit(source!), ExpansionActiveEffects.TransferableBuffs(unit).Count);
				var recipient = _allies.Select(s => s.Unit).OfType<UnitState>().Where(CardApi.Eligible).MaxBy(u => u.Attack);
				effect = count > 0 ? $"可转移 {count} 个增益" : "没有可转增益";
				detail = count > 0 ? $"转给 {recipient?.Name}" : "请换目标";
				action = count > 0 ? "再点选增益" : "";
				break;
			case "FLAME_MARK":
				if (source!.Star >= 3) PreviewRow(_enemies, FlameChange);
				effect = FlameChange(unit);
				detail = (source.Star >= 3 ? "敌方全体" : "单体") + "，回合开始每层 3 点";
				break;
			default:
				effect = d.display_name;
				detail = "";
				break;
		}
		slot.SetActionPreview(effect);
		int cost = PreviewHandCost(card, source, unit.Name, $"{effect}；{detail}");
		BattleHint = $"{d.display_name}　{cost} AP　{effect}　{detail}　{action}";
		RefreshSelection();
	}
}
