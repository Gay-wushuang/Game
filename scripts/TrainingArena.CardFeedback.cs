using Godot;
using Effect = BattleFeedback.Kind;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
	private BattleFeedback _cardNotices = null!;

	// 即时响应是独立结算。把子结算已展示的净变化计入外层的比较基线，
	// 例如反制造成的反伤只属于响应，不再算作外层锦囊对己方的伤害。
	private EffectSnapshot? _effectScope;
	private sealed class EffectSnapshot(TrainingArena arena) : IDisposable
	{
		public readonly EffectSnapshot? Parent = arena._effectScope;
		public readonly Dictionary<UnitState, Dictionary<string, int>> Units =
			arena._allies.Concat(arena._enemies).Select(s => s.Unit).OfType<UnitState>().Distinct().ToDictionary(u => u, EffectValues);
		public int Ap = arena._battle.PlayerActionPoints, EnemyAp = arena._battle.EnemyActionPoints;
		public int Hand = arena._deck.Hand.Count, EnemyHand = arena._aiDeck.Hand.Count;
		public bool HadResponse;

		public void Dispose()
		{
			if (arena._effectScope == this) arena._effectScope = Parent;
		}
	}

	private EffectSnapshot CaptureEffects() => _effectScope = new EffectSnapshot(this);

	private static Dictionary<string, int> EffectValues(UnitState u) => new()
	{
		["生命"] = u.Hp, ["护盾"] = u.ShieldPoints, ["攻击"] = u.Attack, ["星级"] = u.Star,
		["嘲讽"] = u.TauntTurns, ["技能持续"] = u.SkillTurns,
		["易伤"] = CardApi.Round((u.DamageTakenMultiplier - 1) * 100),
		["额外攻击"] = u.ExtraAttacksRemaining, ["怨恨"] = u.GrudgeStacks,
		["灼印"] = u.RuntimeInts.GetValueOrDefault("flame_marks"),
		["磐石"] = u.RuntimeInts.GetValueOrDefault("jade_stacks"), ["结界"] = u.RuntimeInts.GetValueOrDefault("jade_turns"),
		["鸩毒"] = u.RuntimeInts.GetValueOrDefault("venom"), ["灼烧"] = u.RuntimeInts.GetValueOrDefault("sunburn"),
		["沉寂"] = u.RuntimeInts.GetValueOrDefault("dormant"), ["普攻减半"] = u.RuntimeInts.GetValueOrDefault("weakened"),
		["蓄势"] = u.RuntimeInts.GetValueOrDefault("charge_stacks"),
		["金蝉"] = u.RuntimeInts.ContainsKey("cicada_rounds") ? 1 : 0,
		["沉默"] = u.CeasefireTurns > 0 ? 1 : 0, ["绑定"] = u.LinkTurns > 0 ? 1 : 0,
		["潜行"] = u.RuntimeFlags.Contains("stealth") ? 1 : 0,
		["禁攻"] = u.RuntimeFlags.Contains("rest_no_attack") ? 1 : 0,
		["免反伤"] = u.RuntimeFlags.Contains("retaliation_immune") ? 1 : 0,
	};

	private static string PublicEffectKey(string label) => label switch
	{
		"生命" => "hp", "护盾" => "shield", "攻击" => "attack", "星级" => "star",
		"嘲讽" => "taunt", "技能持续" => "skill", "易伤" => "vulnerability",
		"额外攻击" => "extra_attacks", "怨恨" => "grudge", "灼印" => "flame_marks",
		"磐石" => "jade_stacks", "结界" => "jade_turns", "鸩毒" => "venom", "灼烧" => "sunburn",
		"沉寂" => "dormant", "普攻减半" => "weakened",
		"蓄势" => "charge_stacks", "金蝉" => "cicada", "沉默" => "silence", "绑定" => "link",
		"潜行" => "stealth", "禁攻" => "rest_no_attack", "免反伤" => "retaliation_immune",
		_ => ""
	};

	private string ActiveResultText(CardExecutionContext exec, EffectSnapshot before)
	{
		bool player = exec.OwnerDeck == _deck;
		int previousHand = player ? before.EnemyHand : before.Hand;
		int gained = exec.OwnerDeck.Hand.Count - (player ? before.Hand : before.EnemyHand);
		var name = exec.Target?.Name;
		int discarded = Math.Max(0, exec.DrawnCount - gained);
		return exec.Card.Definition.handler_key switch
		{
			"HEAL_PERCENT" when exec.Target?.Hp == exec.Target?.MaxHp &&
				before.Units.Any(s => s.Key == exec.Target && s.Value["生命"] == exec.Target!.MaxHp) => $"{name} 已满血",
			"STEAL_TEMPORARY" => previousHand == 0 ? "对方没有手牌可偷取" :
				gained > 0 ? "获得一张临时牌" : "未能复制手牌",
			"CANCEL_NEXT_ACTIVE" => "将抵消对方下一张可反制的主动锦囊",
			"UNDERMINE" when previousHand == 0 => $"已预埋，对方下回合正常抽牌后随机弃 {_battle.PendingUndermine(exec.OpponentDeck.OwnerId)} 张新牌",
			"UNDERMINE" when _battle.PreventsDiscard(exec.OpponentDeck.OwnerId) => "对方受弃牌保护",
			"DISCARD_DRAW_AP" => _battle.PreventsDiscard(exec.OwnerDeck.OwnerId)
				? $"免弃牌，抽到 {exec.DrawnCount} 张" : $"弃置 {discarded} 张，抽到 {exec.DrawnCount} 张",
			"CONSUME_AP_REFUND_NEXT" => $"下回合初始 AP 设为 {(player ? _battle.PlayerNextTurnActionPointsOverride : _battle.EnemyNextTurnActionPointsOverride)}",
			"CONSUME_AP_DRAW_REFUND" => $"抽到 {exec.DrawnCount} 张，下回合 AP −2",
			"CHAIN_SCHEME" => $"下张主动牌减费 {_battle.RuntimeInts.GetValueOrDefault($"chain:{exec.OwnerDeck.OwnerId}")}",
			"APPLY_DAMAGE_ATTACK_BUFF" when before.Units.Any(s => s.Key == exec.Target && s.Value["易伤"] > 0) => "已有同名效果，增益不叠加",
			"APPLY_GRUDGE" when !(player ? _battle.EnemyUnits : _battle.PlayerUnits).Any(CardApi.Eligible) => "没有可施加怨恨的敌方英雄",
			_ => ""
		};
	}

	private List<string> DisplayEffectChanges(EffectSnapshot before, string fallback = "", CardInstance? source = null)
	{
		var parts = new List<string>();
		foreach (var slot in _allies.Concat(_enemies))
		{
			if (slot.Unit is not { } unit) continue;
			var changes = new List<string>();
			if (!before.Units.TryGetValue(unit, out var old))
			{
				changes.Add("登场");
				_cardNotices.Publish(new(slot, unit.CountsForOutcome ? Effect.Deploy : Effect.Summon, "登场", "deploy"), source);
				for (var parent = before.Parent; parent != null; parent = parent.Parent)
					parent.Units[unit] = EffectValues(unit);
			}
			else foreach (var (key, now) in EffectValues(unit))
			{
				int prior = old[key];
				if (prior == now || (key == "技能持续" && slot.Side == "enemy")) continue;
				changes.Add(key switch
				{
					"金蝉" => now > 0 ? "获得金蝉脱壳" : "金蝉脱壳挡下致命伤",
					"潜行" or "禁攻" or "沉默" or "绑定" or "免反伤" => now > 0 ? $"获得{key}" : $"解除{key}",
					"易伤" => $"易伤 {now - prior:+0;-0}%",
					"嘲讽" or "技能持续" or "结界" or "沉寂" or "普攻减半" => $"{key} {now}回合",
					"生命" or "攻击" or "星级" or "护盾" => $"{key} {prior} → {now}",
					_ => $"{key} {now - prior:+0;-0}"
				});
				var kind = key switch
				{
					"金蝉" when now == 0 => Effect.Cancel,
					"生命" when prior <= 0 && now > 0 => Effect.Revive,
					"生命" => now < prior ? Effect.Damage : Effect.Heal,
					"护盾" => Effect.Shield,
					"沉默" or "禁攻" or "绑定" => Effect.Control,
					"易伤" or "怨恨" or "灼印" or "鸩毒" or "灼烧" or "沉寂" or "普攻减半" => now > prior ? Effect.Debuff : Effect.Buff,
					_ => now < prior ? Effect.Debuff : Effect.Buff
				};
				string shortText = kind switch
				{
					Effect.Cancel when key == "金蝉" => "金蝉免死",
					Effect.Revive => $"复活 +{now}",
					Effect.Heal or Effect.Damage => $"{now - prior:+0;-0}",
					Effect.Shield => $"护盾 {now - prior:+0;-0}",
					_ when key is "攻击" or "星级" => $"{key} {now - prior:+0;-0}",
					_ => changes[^1]
				};
				_cardNotices.Publish(new(slot, kind, shortText, PublicEffectKey(key)), source);
				for (var parent = before.Parent; parent != null; parent = parent.Parent)
					if (parent.Units.TryGetValue(unit, out var snapshot)) snapshot[key] += now - prior;
			}
			if (changes.Count == 0) continue;
			parts.Add($"{unit.Name} {string.Join("，", changes)}");
		}

		if (fallback.Length > 0 && !fallback.EndsWith("已结算")) parts.Add(fallback);
		void Resource(string label, int was, int now)
		{
			if (was == now) return;
			parts.Add($"{label} {was} → {now}");
			var kind = label.EndsWith("AP") ? Effect.Energy : now > was ? Effect.Draw : Effect.Discard;
			_cardNotices.Publish(new(null, kind, $"{label} {now - was:+0;-0}", kind == Effect.Energy ? "ap" : "hand"), source);
		}
		Resource("我方 AP", before.Ap, _battle.PlayerActionPoints);
		Resource("敌方 AP", before.EnemyAp, _battle.EnemyActionPoints);
		Resource("我方手牌", before.Hand, _deck.Hand.Count);
		Resource("敌方手牌", before.EnemyHand, _aiDeck.Hand.Count);
		for (var parent = before.Parent; parent != null; parent = parent.Parent)
		{
			parent.HadResponse = true;
			parent.Ap += _battle.PlayerActionPoints - before.Ap;
			parent.EnemyAp += _battle.EnemyActionPoints - before.EnemyAp;
			parent.Hand += _deck.Hand.Count - before.Hand;
			parent.EnemyHand += _aiDeck.Hand.Count - before.EnemyHand;
		}
		before.Dispose();
		return parts;
	}

	private void ShowEffects(CardInstance card, EffectSnapshot before, string fallback = "")
	{
		if (!card.FaceUp && card.Definition.card_kind == CardDefinition.CardKind.Passive) return;
		if (_relief != null && card.Definition.card_kind == CardDefinition.CardKind.Passive) RecordReliefPassive(card, _battle.CurrentPassiveEvent);
		var parts = DisplayEffectChanges(before, fallback, card);
		if (parts.Count == 0 && before.HadResponse) return;
		if (parts.Count == 0) parts.Add("没有产生额外变化");
		var title = $"{(card.OwnerId == "player" ? "我方" : "敌方")}「{card.Definition.display_name}」";
		AddLog($"[color=ffda85]{title}[/color] {string.Join("　", parts)}");
		string hint = title + parts[0];
		if (parts.Count > 1 && hint.Length + parts[1].Length <= 36) hint += "　" + parts[1];
		if (!_battle.IsFinished) BattleHint = hint;
	}
}
