using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	// 故事、挑战和竞技场沿用关卡规则与原有选牌逻辑。稻草人由 EnemyPhase 跳过。
	private bool IsTrainingDuel => StoryRun.IsTraining && _scenario == null && !N<CheckButton>("DummyMode").ButtonPressed;

	internal static int TrainingFatigue(int round) => 2 * Math.Max(0, round - 20);

	private static string TrainingFatigueHint(int round) => round switch
	{
		< 20 => "",
		20 => "　下轮起双方轮末疲劳，穿盾扣血从 2 点起，每轮递增 2 点",
		_ => $"　本轮结束时，双方英雄各失去 {TrainingFatigue(round)} 点生命（穿盾）"
	};

	// 双方都完成行动后统一扣血，再处理复活、遗言和胜负，避免一方提前少一次行动。
	private void ApplyTrainingFatigue()
	{
		int amount = TrainingFatigue(_turn);
		if (amount == 0) return;
		using var before = CaptureEffects();
		foreach (var slot in _allies.Concat(_enemies))
			if (slot.Unit is { Alive: true, CountsForOutcome: true } hero)
				DamageResolution.Apply(new(null, hero, null, amount, "FATIGUE", BypassShield: true), amount);
		var changes = DisplayEffectChanges(before);
		AddLog($"[color=ffbb88]轮末疲劳[/color] {amount} 点穿盾伤害　{string.Join("；", changes)}");
	}

	private static UnitSlot? TauntTarget(IEnumerable<UnitSlot> row) =>
		row.FirstOrDefault(slot => slot.Unit is { Alive: true, TauntTurns: > 0 });

	// 在施法方下次回合开始时计时，避免敌方刚开嘲讽就少掉一轮。
	private void TickTrainingAiSkills()
	{
		foreach (var slot in _enemies)
			if (slot.Unit is { } unit)
			{
				unit.Cooldown = Math.Max(0, unit.Cooldown - 1);
				unit.SkillTurns = Math.Max(0, unit.SkillTurns - 1);
				unit.TauntTurns = Math.Max(0, unit.TauntTurns - 1);
				TickLink(unit, _allies);
			}
		foreach (var slot in _allies)
			if (slot.Unit is { DebuffTurns: > 0 } unit && --unit.DebuffTurns == 0)
			{
				unit.Attack += unit.AttackRestore;
				unit.AttackRestore = 0;
			}
	}

	private int LinkHpLoss(UnitState unit, int hits = 1) => Math.Max(0,
		hits * DamageResolution.ModifyNormalDamage(unit, ExpansionActiveEffects.LinkDamage, _battle.Turn) - unit.ShieldPoints);

	private async Task<int> UseTrainingSkills(int attacksLeft)
	{
		if (_battle.HeroActionsRestricted("ai")) return attacksLeft;
		foreach (var slot in _enemies)
		{
			if (_battle.IsFinished) return attacksLeft;
			if (slot.Unit is not { Alive: true, Cooldown: <= 0, CeasefireTurns: <= 0, Definition: HeroDefinition hero } unit) continue;
			var threat = _allies.Where(s => s.Unit is { Alive: true, CountsForOutcome: true }).MaxBy(s => s.Unit!.Attack);
			if (threat == null) return attacksLeft;
			var priorAp = _battle.EnemyActionPoints;
			int skill = 0;
			UnitSlot? target = threat;
			var allies = _enemies.Where(s => CardApi.Eligible(s.Unit)).ToArray();
			var foes = _allies.Where(s => CardApi.Eligible(s.Unit)).ToArray();
			switch (unit.Id)
			{
				case "hero_role_1":
					if (allies.Length < 2 || unit.TauntTurns > 0) continue;
					break;
				case "hero_role_2":
					if (priorAp <= 0 || !CanAttack(unit) || unit.SkillTurns > 0) continue;
					break;
				case "hero_role_3":
					if (priorAp <= 1 || _aiDeck.Hand.Count >= DeckState.HandLimit ||
						_aiDeck.Hand.Any(c => c.Definition.handler_key == "HEAVENLY_REINFORCEMENT" &&
							c.CanPlay && AiCardLegal(c) && AiEffectiveCost(c) == priorAp) ||
						(_deck.Hand.Count == 0 && !CanAttack(unit))) continue;
					break;
				case "hero_role_4":
					var linked = IsTrainingDuel ? TrainingLinkTarget(unit, priorAp) : null;
					if (linked != null) { skill = 1; target = linked; }
					else if (LinkWard(unit, true) is { ShieldPoints: < 10 } ward && ward.Hp * 4 < 3 * ward.MaxHp) skill = 1;
					else if (threat.Unit!.Attack <= 0 && unit.Hp == unit.MaxHp) continue;
					break;
				case "hero_role_5":
					if (allies.Length < 2 || unit.Hp * 5 <= unit.MaxHp || unit.RuntimeInts.GetValueOrDefault("jade_turns") > 0) continue;
					break;
				case "hero_role_6":
					int pierce = HeroEffects.Pierce(unit);
					target = foes.Where(s => s.Unit!.Hp <= pierce || s.Unit.ShieldPoints >= 12 ||
							s.Unit.Attack >= 17 && s.Unit.TauntTurns == 0 && foes.Any(t => t.Unit!.TauntTurns > 0) ||
							PreviewHpDamage(s.Unit, unit.Attack) * 2 < unit.Attack || unit.Hp <= PreviewHpDamage(unit, Retaliation(unit, s.Unit)))
						.MaxBy(s => (s.Unit!.Hp <= pierce ? 100 : 0) + s.Unit.ShieldPoints + s.Unit.Attack);
					if (target == null || attacksLeft == 0) continue;
					break;
				case "hero_role_7":
					if (priorAp < 3 || _battle.PendingUndermine("player") > 0 ||
						_battle.Passives.Any(p => p.OwnerId == "ai" && p.Card.Definition.handler_key == "CANCEL_DRAW")) continue;
					break;
				case "hero_role_8":
					if (foes.Length >= 3 && unit.Hp > 20 && priorAp >= 2) skill = 1;
					else target = foes.MaxBy(s => (s.Unit!.RuntimeInts.GetValueOrDefault("flame_marks") > 0 ? 25 : 0)
						+ (s.Unit.Hp <= 8 ? 50 : 0) + s.Unit.Attack - s.Unit.ShieldPoints);
					break;
				default: continue;
			}
			int index = target?.SlotIndex ?? -1;
			if (HeroSkillError(unit, skill, ai: true, targetIndex: index).Length > 0) continue;
			await CastHeroSkill(slot, skill, index, ai: true);
			if (unit.Id == "hero_role_6") attacksLeft--;
		}
		return attacksLeft;
	}

	// 共衰的伤害由破镜重圆造成。绑定前先确认有牌、能付费，并且祭司能承受反噬。
	private UnitSlot? TrainingLinkTarget(UnitState priest, int ap)
	{
		if (priest.Hp <= LinkHpLoss(priest) || priest.LinkTurns > 0 ||
			!_aiDeck.Hand.Any(c => c.CanPlay && c.Definition.handler_key == "MEND_BROKEN_MIRROR"
				&& EffectiveCardCost(c, "ai", ap, priest) <= ap)) return null;
		return _allies.Where(s => CardApi.Eligible(s.Unit))
			.Where(s => {
				var foe = s.Unit!;
				var damage = LinkHpLoss(foe);
				return damage >= foe.Hp || (damage > 0 && foe.Hp * 3 <= foe.MaxHp &&
					priest.Hp * 2 > priest.MaxHp && damage >= LinkHpLoss(priest));
			})
			.MaxBy(s => (LinkHpLoss(s.Unit!) >= s.Unit!.Hp ? 150 : 0) + s.Unit.Attack);
	}

	private async Task<bool> TryTrainingReinforcement()
	{
		// 升过星的英雄能带来强化援军。零星只在已有队友半血时优先带盾入场。
		var source = _enemies.Select(s => s.Unit).Where(CardApi.Eligible).MaxBy(u => u!.Star);
		if (source == null || source.Star == 0 && !_enemies.Any(s => CardApi.Eligible(s.Unit) && s.Unit!.Hp * 2 <= s.Unit.MaxHp)) return false;
		int ap = _battle.EnemyActionPoints;
		var card = _aiDeck.Hand.FirstOrDefault(c => c.CanPlay && c.Definition.handler_key == "HEAVENLY_REINFORCEMENT"
			&& AiCardLegal(c) && EffectiveCardCost(c, "ai", ap, source) < ap);
		if (card == null) return false;
		await ResolveActiveCard(card, source, source, ai: true);
		return !_aiDeck.Hand.Contains(card);
	}

	private async Task PlaceAiPassive(CardInstance card)
	{
		var gateIndex = _battle.NextPassiveGateIndex("ai");
		if (!_battle.TryPlacePassive("ai", gateIndex, card)) return;
		if (!_aiDeck.SetPassive(card)) { _battle.RemovePassive(card); return; }
		var priorAp = _battle.EnemyActionPoints;
		_battle.EnemyActionPoints -= AiEffectiveCost(card);
		ConsumeEnemyFreeCard(card, null);
		await OnPassivePlaced(card, _aiDeck, gateIndex, priorAp);
	}

	private sealed record TrainingPlay(CardInstance Card, UnitState? Source, UnitState? Target, float Score);

	private async Task PlayTrainingAiTurn(int cardsLeft = 2)
	{
		int attacksLeft = await UseTrainingSkills(_turn <= 4 ? 1 : 2);
		// 两张牌允许升星、增攻、进攻形成配合。普攻基础次数仍限制在部署期一次，之后两次。
		// 部署阶段已打出的锦囊由调用方预先扣除。
		var tried = new HashSet<CardInstance>();
		// 失败的牌不占次数，也不反复尝试。每次行动后重新读取 AP、可行动英雄及存活目标。
		while (!_battle.IsFinished)
		{
			List<UnitSlot> ready = _battle.HeroActionsRestricted("ai") ? [] :
				_enemies.Where(s => CanAttack(s.Unit) && (attacksLeft > 0 || s.Unit!.HasAttackedThisTurn)).ToList();
			var attack = _battle.EnemyActionPoints > 0 ? BestTrainingAttack(ready) : default;
			var play = cardsLeft > 0 ? ChooseTrainingCard(ready, tried, cardsLeft) : null;
			// 异议会被己方小额反伤消耗。替身术只挡致命伤，不需要推迟。
			if (play != null && attack.Score > 0 && play.Score > attack.Score
				&& play.Card.Definition.handler_key == "CANCEL_DAMAGE"
				&& _battle.EnemyActionPoints >= 1 + AiEffectiveCost(play.Card))
			{
				var striker = attack.Attacker.Unit!;
				int counter = PreviewHpDamage(striker, Retaliation(striker, attack.Defender.Unit!));
				if (counter < striker.Hp && counter * 5 < striker.MaxHp) play = null;
			}
			if (play != null && play.Score > Math.Max(0, attack.Score))
			{
				tried.Add(play.Card);
				if (play.Card.Definition.card_kind == CardDefinition.CardKind.Passive) await PlaceAiPassive(play.Card);
				else await ResolveActiveCard(play.Card, play.Source, play.Target, ai: true);
				if (!_aiDeck.Hand.Contains(play.Card)) cardsLeft--;
			}
			else if (attack.Score > 0)
			{
				// 追加攻击仍扣行动点，只有英雄的第一次普攻占用队伍的基础次数。
				if (!attack.Attacker.Unit!.HasAttackedThisTurn) attacksLeft--;
				await ResolveAttack(attack.Attacker, attack.Defender, ai: true);
			}
			else break;
		}
	}

	// 同一套选敌评分用于 AI 决策和试战的公开预告。预览可传入模拟了牌效的副本。
	private (UnitSlot Attacker, UnitSlot Defender, float Score) BestTrainingAttack(
		IEnumerable<UnitSlot> ready, Func<UnitSlot, UnitState?>? projected = null, bool freshTurn = false)
	{
		UnitState? State(UnitSlot slot) => projected == null ? slot.Unit : projected(slot);
		var taunt = _allies.FirstOrDefault(s => State(s) is { Alive: true, TauntTurns: > 0 });
		return (from a in ready
				let attacker = State(a)
				where attacker?.Alive == true
				from d in _allies
				let defender = State(d)
				where defender?.Alive == true && (taunt == null || taunt == d)
				let score = TrainingAttackScore(attacker!, defender!, _allies, freshTurn)
				orderby score descending
				select (Attacker: a, Defender: d, Score: score)).FirstOrDefault();
	}

	private float TrainingAttackScore(UnitState a, UnitState d, IEnumerable<UnitSlot> defenders, bool freshTurn = false)
	{
		int raw = BattleRules.CalculateAttackValue(a, d);
		var (guard, share) = JadeWard(d, raw, defenders);
		raw -= share;
		int damage = PreviewHpDamage(d, raw);
		int sharedLoss = guard?.Unit is { } protector ? PreviewHpDamage(protector, share) : 0;
		int counter = PreviewHpDamage(a, Retaliation(a, d));
		int shield = Math.Min(d.ShieldPoints, DamageResolution.ModifyNormalDamage(d, raw, _battle.Turn));
		float lethal = d.CountsForOutcome && damage >= d.Hp ? 150 : 0;
		float risk = counter >= a.Hp ? 45 : 0;
		if (guard?.Unit is { } ward && sharedLoss >= ward.Hp) lethal += 100;
		return lethal - risk + sharedLoss * .8f + Math.Min(damage, d.Hp) * 1.3f + shield * .8f - counter * .55f
			+ d.Attack * .22f + (1f - (float)d.Hp / d.MaxHp) * 12f + (!freshTurn && a.HasAttackedThisTurn ? 7 : 0);
	}

	private TrainingPlay? ChooseTrainingCard(List<UnitSlot> ready, HashSet<CardInstance> tried, int cardsLeft)
	{
		var friends = _enemies.Where(s => CardApi.Eligible(s.Unit)).Select(s => s.Unit!).ToArray();
		var foes = _allies.Where(s => CardApi.Eligible(s.Unit)).Select(s => s.Unit!).ToArray();
		if (friends.Length == 0) return null;
		var weakest = friends.MinBy(u => (float)u.Hp / u.MaxHp)!;
		var striker = ready.Select(s => s.Unit!).Where(CardApi.Eligible).MaxBy(u => u.Attack);
		int ap = _battle.EnemyActionPoints;
		TrainingPlay? best = null;
		foreach (var card in _aiDeck.Hand)
		{
			if (!card.CanPlay || tried.Contains(card) || !AiCardLegal(card)) continue;
			var def = card.Definition;
			bool passive = def.card_kind == CardDefinition.CardKind.Passive;
			// tags 提供通用优先级。具体效果按处理器和实时数值校验，不根据名字或卡号判断。
			float score = TrainingTagScore(def.tags, weakest, ready.Count > 0, _aiDeck.Hand.Count);
			var source = friends.MaxBy(u => u.Star)!;
			UnitState? target = foes.MaxBy(u => u.Attack);
			switch (def.handler_key)
			{
				case "STAR_UP":
					source = friends.Where(u => u.Star < 6).MaxBy(u => u.Attack + (!_battle.HeroActionsRestricted("ai") && CanAttack(u) ? 30 : 0)
						+ (u.Star is 0 or 3 ? 40 : 0))!;
					if (source == null) continue;
					break;
				case "HEAL_PERCENT":
					source = weakest;
					if (source.Hp >= source.MaxHp) continue;
					break;
				case "RECUPERATE":
					if (friends.All(u => u.Hp >= u.MaxHp)) continue;
					if (source.Star < 4 && ready.Count > 0 && ap > 0) score = 1;
					break;
				case "APPLY_SHIELD":
					// 持续护盾已够挡一轮时，把重甲留给缺盾队友，避免后期只堆盾等疲劳。
					source = friends.Where(u => u.ShieldPoints * 4 < u.MaxHp)
						.MinBy(u => (float)(u.Hp + u.ShieldPoints) / u.MaxHp)!;
					if (source == null) continue;
					break;
				case "CICADA_ESCAPE":
					source = weakest;
					break;
				case "APPLY_DAMAGE_ATTACK_BUFF":
				case "EXTRA_ATTACK_BUFF":
				case "COVERT_PASSAGE":
					if (striker == null || foes.Length == 0) continue;
					source = striker;
					int swings = def.handler_key == "EXTRA_ATTACK_BUFF" && !source.HasAttackedThisTurn ? 2 : 1;
					if (ap - EffectiveCardCost(card, "ai", ap, source) < swings) continue;
					break;
				case "DEAL_DAMAGE":
				case "TRUE_DAMAGE":
					int Hit(UnitState u) => def.handler_key == "TRUE_DAMAGE"
						? CardApi.Round(u.MaxHp * ParamFloat(def, "max_hp_ratio", .35f))
						: PreviewHpDamage(u, Param(def, "damage", 25));
					target = foes.MaxBy(u => (Hit(u) >= u.Hp ? 200 : 0) + Math.Min(Hit(u), u.Hp) + u.Attack * .2f);
					if (target == null) continue;
					score = Hit(target) >= target.Hp ? 145 : Math.Max(Hit(target), score);
					break;
				case "DESPERATE_GAMBIT":
					source = friends.MaxBy(u => u.Hp)!;
					if (source.Hp <= 1) continue;
					break;
				case "FLAME_MARK":
					target = foes.Where(u => u.RuntimeInts.GetValueOrDefault("flame_marks") < 5).MaxBy(u => u.Hp);
					if (target == null) continue;
					break;
				case "GRAFT_BUFF":
					target = foes.MaxBy(u => ExpansionActiveEffects.TransferableBuffs(u).Count);
					break;
				case "MEND_BROKEN_MIRROR":
					var linked = ExpansionActiveEffects.LinkedParticipants(_battle).GroupBy(u => u).ToArray();
					if (linked.Any(g => friends.Contains(g.Key) && LinkHpLoss(g.Key, g.Count()) >= g.Key.Hp)) continue;
					var victims = linked.Where(g => foes.Contains(g.Key)).ToArray();
					if (victims.Length == 0) continue;
					score = victims.Any(g => LinkHpLoss(g.Key, g.Count()) >= g.Key.Hp) ? 165 : 32;
					break;
				case "SILENCE":
					target = foes.Where(u => u.CeasefireTurns == 0 && u.Cooldown <= 1).MaxBy(u => u.Attack);
					if (target == null) continue;
					break;
				case "BACKLASH_CURSE":
					source = friends.Where(u => EffectiveCardCost(card, "ai", ap, u) <= ap).MaxBy(u => u.Star)!;
					if (source == null || foes.Length == 0) continue;
					if (source.Star < 4 && friends.Any(u => PreviewHpDamage(u, source.Star >= 3 ? 4 : 8) >= u.Hp)) continue;
					break;
				// 先布置配合牌，再评估是否能献祭或连锁。触发前配合牌仍可能离场。
				case "BLOOD_SACRIFICE" when !_battle.Passives.Any(p => p.OwnerId == "ai" && p.Card != card):
				case "CHAIN_REACTION" when !_battle.Passives.Any(p => p.OwnerId == "ai" && PassiveTriggerResolver.CanChain(p.Card)):
				case "STEAL_DAYLIGHT" when cardsLeft < 2:
				case "STEAL_TEMPORARY" when _deck.Hand.Count == 0:
				case "UNDERMINE" when _battle.PreventsDiscard("player") || _battle.RuntimeInts.ContainsKey("mirage_seal:player"):
				case "UNDERMINE" when _deck.Hand.Count == 0 && _battle.Passives.Any(p =>
					p.OwnerId == "ai" && p.Card.Definition.handler_key == "CANCEL_DRAW"):
				case "CANCEL_DRAW" when _battle.PendingUndermine("player") > 0 ||
					_battle.RuntimeInts.ContainsKey("mirage_seal:player"):
					continue;
				case "UNDERMINE" when _deck.Hand.Count == 0:
					// 随机弃一张对下回合的影响有限，优先保障本回合输出和防护。
					if (source.Star < 3) score = 7;
					break;
				case "CONSUME_AP_REFUND_NEXT":
					// X+1 会覆盖下回合基础行动点，不能把余量不足的存费当增益。
					if (_battle.EnemyZeroNextTurnActionPoints ||
						ap + Param(def, "next_turn_set_offset", 1) <= (_battle.EnemyNextTurnActionPointsOverride ?? _rules.EnemyStartingAp)) continue;
					if (ready.Count > 0) score = 1;
					break;
				case "CONSUME_AP_DRAW_REFUND":
					if (cardsLeft < 2 && (ready.Count == 0 || ready.Count <= ap)) continue;
					if (ready.Count > 0) score = 1;
					break;
			}
			if (EffectiveCardCost(card, "ai", ap, passive ? null : source) > ap) continue;
			target = def.target_kind switch
			{
				CardDefinition.TargetKind.AllyHero => source,
				CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyEnemyPair => target,
				_ => null,
			};
			if (score > (best?.Score ?? 0)) best = new(card, source, target, score);
		}
		return best;
	}

	private static float TrainingTagScore(string[] tags, UnitState weakest, bool canAttack, int hand)
	{
		bool danger = weakest.Hp * 2 <= weakest.MaxHp;
		return tags.FirstOrDefault() switch
		{
			"升星" => 100,
			"增攻" when tags.Contains("蓄力") => 38,
			"增攻" => canAttack ? (tags.Contains("额外攻击") ? 85 : 55) : 0,
			"防护" => danger ? 46 : 16,
			"回复" => danger ? 49 : 12,
			"复活" => danger ? 78 : 28,
			"控制" => tags.Contains("禁攻") && tags.Contains("沉默") ? 64 : 21,
			"反制" => tags.Contains("阻止抽牌") ? 40 : 19,
			"伤害" => tags.Contains("真伤") ? 44 : tags.Contains("持续") ? 33 : 20,
			"抽牌" or "补牌" => hand <= 2 ? 32 : 8,
			"行动点" or "复制" => 14,
			"部署" => 60,
			_ => 10,
		};
	}
}
