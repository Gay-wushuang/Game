using Godot;
using Effect = BattleFeedback.Kind;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
	private BattleFeedback _cardNotices = null!;

	// 召唤和临时部署可以覆盖阵亡者的位置，只有同一单位才比较前后数值。
	private sealed record EffectSnapshot(Dictionary<UnitState, Dictionary<string, int>> Units,
		int Ap, int EnemyAp, int Hand, int EnemyHand);

	private static Dictionary<string, int> EffectValues(UnitState u) => new()
	{
		["生命"] = u.Hp, ["护盾"] = u.ShieldPoints, ["攻击"] = u.Attack, ["星级"] = u.Star,
		["嘲讽"] = u.TauntTurns, ["技能持续"] = u.SkillTurns,
		["易伤"] = CardApi.Round((u.DamageTakenMultiplier - 1) * 100),
		["额外攻击"] = u.ExtraAttacksRemaining, ["怨恨"] = u.GrudgeStacks,
		["灼印"] = u.RuntimeInts.GetValueOrDefault("flame_marks"),
		["蓄势"] = u.RuntimeInts.GetValueOrDefault("charge_stacks"),
		["替身"] = u.RuntimeInts.ContainsKey("cicada_rounds") ? 1 : 0,
		["沉默"] = u.CeasefireTurns > 0 ? 1 : 0, ["绑定"] = u.LinkTurns > 0 ? 1 : 0,
		["潜行"] = u.RuntimeFlags.Contains("stealth") ? 1 : 0,
		["禁攻"] = u.RuntimeFlags.Contains("rest_no_attack") ? 1 : 0,
		["免反伤"] = u.RuntimeFlags.Contains("retaliation_immune") ? 1 : 0,
	};

	private EffectSnapshot CaptureEffects() => new(
		_allies.Concat(_enemies).Select(s => s.Unit).OfType<UnitState>().Distinct().ToDictionary(u => u, EffectValues),
		_battle.PlayerActionPoints, _battle.EnemyActionPoints, _deck.Hand.Count, _aiDeck.Hand.Count);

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
			"DISCARD_DRAW_AP" => _battle.PreventsDiscard(exec.OwnerDeck.OwnerId)
				? $"免弃牌，抽到 {exec.DrawnCount} 张" : $"弃置 {discarded} 张，抽到 {exec.DrawnCount} 张",
			"CONSUME_AP_REFUND_NEXT" => $"下回合初始 AP 设为 {(player ? _battle.PlayerNextTurnActionPointsOverride : _battle.EnemyNextTurnActionPointsOverride)}",
			"CONSUME_AP_DRAW_REFUND" => $"抽到 {exec.DrawnCount} 张，下回合 AP −2",
			"CHAIN_SCHEME" => $"下张主动牌减费 {_battle.RuntimeInts.GetValueOrDefault($"chain:{exec.OwnerDeck.OwnerId}")}",
			"APPLY_DAMAGE_ATTACK_BUFF" when before.Units.Any(s => s.Key == exec.Target && s.Value["易伤"] > 0) => "已有同甘共苦，效果不叠加",
			"APPLY_GRUDGE" when !(player ? _battle.EnemyUnits : _battle.PlayerUnits).Any(CardApi.Eligible) => "没有可施加怨恨的敌方英雄",
			_ => ""
		};
	}

	private List<string> DisplayEffectChanges(EffectSnapshot before, string fallback = "")
	{
		var parts = new List<string>();
		foreach (var slot in _allies.Concat(_enemies))
		{
			if (slot.Unit is not { } unit) continue;
			var changes = new List<string>();
			if (!before.Units.TryGetValue(unit, out var old))
			{
				changes.Add("登场");
				_cardNotices.Play(slot, unit.CountsForOutcome ? Effect.Deploy : Effect.Summon, "登场");
			}
			else foreach (var (key, now) in EffectValues(unit))
			{
				int prior = old[key];
				if (prior == now || (key == "技能持续" && slot.Side == "enemy")) continue;
				changes.Add(key switch
				{
					"潜行" or "禁攻" or "替身" or "沉默" or "绑定" or "免反伤" => now > 0 ? $"获得{key}" : $"解除{key}",
					"易伤" => $"易伤 {now - prior:+0;-0}%",
					"嘲讽" or "技能持续" => $"{key} {now}回合",
					"生命" or "攻击" or "星级" or "护盾" => $"{key} {prior} → {now}",
					_ => $"{key} {now - prior:+0;-0}"
				});
				var kind = key switch
				{
					"生命" when prior <= 0 && now > 0 => Effect.Revive,
					"生命" => now < prior ? Effect.Damage : Effect.Heal,
					"护盾" => Effect.Shield,
					"沉默" or "禁攻" or "绑定" => Effect.Control,
					"易伤" or "怨恨" or "灼印" => now > prior ? Effect.Debuff : Effect.Buff,
					_ => now < prior ? Effect.Debuff : Effect.Buff
				};
				string shortText = kind switch
				{
					Effect.Revive => $"复活 +{now}",
					Effect.Heal or Effect.Damage => $"{now - prior:+0;-0}",
					Effect.Shield => $"护盾 {now - prior:+0;-0}",
					_ when key is "攻击" or "星级" => $"{key} {now - prior:+0;-0}",
					_ => changes[^1]
				};
				_cardNotices.Play(slot, kind, shortText);
			}
			if (changes.Count == 0) continue;
			parts.Add($"{unit.Name} {string.Join("，", changes)}");
		}

		if (fallback.Length > 0 && (parts.Count == 0 || !fallback.EndsWith("已结算"))) parts.Add(fallback);
		void Resource(string label, int was, int now)
		{
			if (was == now) return;
			parts.Add($"{label} {was} → {now}");
			var kind = label.EndsWith("AP") ? Effect.Energy : now > was ? Effect.Draw : Effect.Discard;
			_cardNotices.Play(null, kind, $"{label} {now - was:+0;-0}");
		}
		Resource("我方 AP", before.Ap, _battle.PlayerActionPoints);
		Resource("敌方 AP", before.EnemyAp, _battle.EnemyActionPoints);
		Resource("我方手牌", before.Hand, _deck.Hand.Count);
		Resource("敌方手牌", before.EnemyHand, _aiDeck.Hand.Count);
		return parts;
	}

	private void ShowEffects(CardInstance card, EffectSnapshot before, string fallback = "")
	{
		var parts = DisplayEffectChanges(before, fallback);
		if (parts.Count == 0) parts.Add("没有产生额外变化");
		var title = $"{(card.OwnerId == "player" ? "我方" : "敌方")}「{card.Definition.display_name}」";
		AddLog($"[color=ffda85]{title}[/color] {string.Join("　", parts)}");
		string hint = title + parts[0];
		if (parts.Count > 1 && hint.Length + parts[1].Length <= 36) hint += "　" + parts[1];
		if (!_battle.IsFinished) BattleHint = hint;
	}
}
