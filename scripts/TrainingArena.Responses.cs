using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	// Lua 必须在下一段效果开始前拿到本次抽牌或伤害的结果。
	// 这两个窗口没有玩家选择。复用规则与离场处理，保留外层事件和正在枚举的单位列表。
	private bool TriggerImmediate(DeckState owner, PassiveEventContext current)
	{
		var previous = _battle.CurrentPassiveEvent;
		_battle.CurrentPassiveEvent = current;
		try
		{
			foreach (var placed in _battle.MatchingPassives(owner.OwnerId, current.EventKey).ToArray())
			{
				if (!PassiveTriggerResolver.CanTrigger(placed, current, _battle)) continue;
				var card = placed.Card;
				var stays = PassiveTriggerResolver.StaysInGate(card, current.EventKey);
				if (!stays) _battle.RemovePassive(card);
				card.FaceUp = true;
				var exec = CardContext(card, current.SourceUnit, current.SubjectUnit, owner == _aiDeck, sync: false);
				using var before = CaptureEffects();
				var resolved = _cardResolver.Resolve(exec, out var error) || error == "CANCELLED" && exec.Cancelled;
				if (resolved)
				{
					PassiveTriggerResolver.ResolveChain(exec);
					var summary = PassiveResultText(exec, current);
					_cardNotices.RevealResponse(card);
					ShowEffects(card, before, summary);
					if (exec.Cancelled && current.SubjectUnit != null)
					{
						var row = owner == _deck ? _allies : _enemies;
						if (row.FirstOrDefault(slot => slot.Unit == current.SubjectUnit) is { } slot)
							_cardNotices.Publish(new(slot, BattleFeedback.Kind.Cancel, "抵消伤害", "cancel"), card);
					}
				}
				else AddLog($"[color=ff6666]伏牌结算失败[/color] 「{card.Definition.display_name}」{error}");
				foreach (var mirror in BoundMirrors(card, owner.OwnerId))
				{
					if (resolved)
					{
						mirror.Card.FaceUp = true;
						_cardNotices.RevealResponse(mirror.Card);
					}
					ApplyMirror(mirror, card, resolved);
				}
				if (!stays) PassiveTriggerResolver.FinishLeaving(owner, card, resolved);
				if (exec.Cancelled) return true;
			}
			return false;
		}
		finally { _battle.CurrentPassiveEvent = previous; }
	}

	private IReadOnlyList<CardInstance> DrawWithResponses(DeckState owner, int count)
	{
		if (count <= 0 || owner.Hand.Count >= DeckState.HandLimit) return [];
		owner.PrepareDrawPile(count);
		if (TriggerImmediate(owner == _deck ? _aiDeck : _deck,
			new() { EventKey = "BEFORE_DRAW", SubjectOwnerId = owner.OwnerId })) return [];
		return owner.Draw(count);
	}

	private DamageResult ApplyCardDamage(DamageRequest request, int amount)
	{
		var target = request.Target;
		if (request.IsLifeCost || request.SuppressRecursiveResponses || request.Tag == "TRUE" || amount <= 0)
			return DamageResolution.Apply(request, amount);
		var player = _allies.Any(slot => slot.Unit == target);
		var index = (player ? _allies : _enemies).FindIndex(slot => slot.Unit == target);
		var blocked = index >= 0 && TriggerImmediate(player ? _deck : _aiDeck, new()
		{
			EventKey = "BEFORE_DAMAGE", SourceUnit = request.Source, SubjectUnit = target,
			SubjectCard = request.Card, AttackTarget = target, AttackTargetSlot = index, DamageTag = request.Tag,
			PendingDamage = request.Tag == "NORMAL" ? DamageResolution.PreviewHpDamage(target, amount)
				: Math.Max(0, amount - (request.BypassShield ? 0 : target.ShieldPoints)),
		});
		return DamageResolution.Apply(request, amount, blocked);
	}

	private BattleState.PlacedPassive[] BoundMirrors(CardInstance subject, string ownerId) =>
		!ExpansionPassiveEffects.MirrorSafeHandlers.Contains(subject.Definition.handler_key) ? [] :
		_battle.Passives.Where(p => p.OwnerId != ownerId && p.Card.Definition.handler_key == "MIRROR_ILLUSION"
			&& p.Card.RuntimeStrings.GetValueOrDefault("mirror_instance") == subject.InstanceId).OrderBy(p => p.SlotIndex).ToArray();

	private void ApplyMirror(BattleState.PlacedPassive placed, CardInstance subject, bool resolved)
	{
		var mirror = placed.Card;
		_battle.RemovePassive(mirror);
		var exec = CardContext(mirror, ai: placed.OwnerId == "ai", sync: false);
		if (resolved)
		{
			using var before = CaptureEffects();
			ExpansionPassiveEffects.CopyEffect(exec, subject);
			ShowEffects(mirror, before, $"复制「{subject.Definition.display_name}」");
		}
		else AddLog("[color=ffcc88]镜像[/color] 记录的伏牌未能生效，镜像随之解除。");
		PassiveTriggerResolver.FinishLeaving(exec.OwnerDeck, mirror, resolved);
	}

	private async Task ResolveChargedAttacks(List<UnitSlot> row, bool ai)
	{
		foreach (var slot in row)
		{
			if (slot.Unit is not { Alive: true } unit || !unit.RuntimeInts.TryGetValue("charge_stacks", out int stacks)) continue;
			if (stacks > 1)
			{
				unit.RuntimeInts["charge_stacks"] = stacks - 1;
				_cardNotices.Publish(new(slot, BattleFeedback.Kind.Buff, $"蓄势剩余 {stacks - 1} 层", "charge_stacks"));
				continue;
			}
			unit.RuntimeInts.Remove("charge_stacks");
			if (unit.RuntimeInts.Remove("charge_bonus", out int gain)) unit.Attack = Math.Max(0, unit.Attack - gain);
			var targets = (ai ? _allies : _enemies).Where(s => s.Unit is { Alive: true, CountsForOutcome: true }).ToArray();
			if (targets.Length == 0 || !unit.CanAttack || unit.RuntimeInts.GetValueOrDefault("dormant") > 0 || unit.RuntimeFlags.Contains("rest_no_attack"))
			{
				AddLog($"{unit.Name} 当前无法攻击，跳过蓄力后的额外攻击。");
				continue;
			}
			var target = ai ? targets[_battle.Random.Next(targets.Length)] :
				targets[await AskPick($"蓄力完成　为{unit.Name}选择攻击目标",
					targets.Select(s => $"{s.SlotIndex + 1} 号位　{s.Unit!.Name}　HP {s.Unit.Hp}").ToArray())];
			AddLog($"[color=ffcc66]蓄力完成[/color] {unit.Name} 发动免费额外攻击。");
			await ResolveAttack(slot, target, ai, free: true);
			if (_battle.IsFinished) return;
		}
	}

	private static void EndBreaker(UnitState unit)
	{
		if (unit.RuntimeInts.Remove("breaker_bonus", out int gain)) unit.Attack = Math.Max(0, unit.Attack - gain);
		unit.RuntimeInts.Remove("breaker_rounds");
		unit.RuntimeInts.Remove("breaker_applied_round");
	}

	// 回合中施加的标记从下一个完整敌我轮次开始计数。负数代表持续至触发。
	private bool Expires(UnitState unit, string key)
	{
		var timers = unit.RuntimeInts;
		if (timers.GetValueOrDefault(key + "_applied_round") >= _turn ||
			!timers.TryGetValue(key + "_rounds", out int left) || left <= 0) return false;
		if (--left > 0) { timers[key + "_rounds"] = left; return false; }
		timers.Remove(key + "_applied_round");
		timers.Remove(key + "_rounds");
		return true;
	}

	private void TickFullRounds()
	{
		foreach (var slot in _allies.Concat(_enemies))
		{
			if (slot.Unit is not { Alive: true } unit) continue;
			if (Expires(unit, "cicada")) unit.RuntimeInts.Remove("cicada_heal_pct");
			if (Expires(unit, "breaker")) EndBreaker(unit);
			if (!Expires(unit, "temporary")) continue;
			unit.RuntimeInts.Remove("temporary_release_star", out int release);
			if (release >= 4)
			{
				int finalStar = release >= 5 ? 1 : 0;
				unit.LowerStarTo(finalStar);
				unit.Star = finalStar;
			}
			else
			{
				slot.SetUnit(null);
				AddLog($"{unit.Name} 临时部署到期，离场。");
			}
		}
		SynchronizeBattleState();
	}
}
